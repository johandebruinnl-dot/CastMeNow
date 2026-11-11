using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

internal sealed class NwbRoadLookup(HttpClient client, TimeProvider? clock = null)
{
    private const string Endpoint = "https://api.pdok.nl/rws/nationaal-wegenbestand-wegen/ogc/v1/collections/";
    private const int PageSize = 256;
    private const int MaximumPages = 2;
    private const int MaximumPageBytes = 1024 * 1024;
    private const int MaximumEntriesPerCollection = 64;
    private const int MaximumActiveQueries = 4;
    private static readonly TimeSpan LookupBudget = TimeSpan.FromMilliseconds(1800);
    private static readonly TimeSpan QueryBudget = TimeSpan.FromMilliseconds(1450);
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(6);
    private static readonly TimeSpan NegativeCacheDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OutageBackoff = TimeSpan.FromSeconds(30);

    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly object gate = new();
    private readonly Dictionary<string, CacheEntry<NwbRoadSection>> roads = new();
    private readonly Dictionary<string, CacheEntry<NwbHectopoint>> hectopoints = new();
    private DateTimeOffset retryAfter;
    private int activeQueries;

    public async Task<NwbRoadMatch?> MatchAsync(NwbCoordinate[][] paths, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bounds = BoundingBox(paths);
        if (bounds is null) return null;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(LookupBudget);
        NwbRoadMatch? match = null;
        try
        {
            var roadQuery = GetOrStart(roads, "wegvakken", "bbox=" + bounds, ReadRoad);
            if (roadQuery is null || await roadQuery.WaitAsync(budget.Token) is not { } sections
                || sections.Select(road => road.Id).Distinct().Count() != sections.Length)
                return null;

            cancellationToken.ThrowIfCancellationRequested();
            match = NwbRoadMatcher.Match(paths, sections);
            if (match?.SectionIds is not [var sectionId]) return match;
            var section = sections.First(road => road.Id == sectionId);
            if (section.Carriageway != "HR" || section.RoadNumber is not { } number
                || number[0] is not ('A' or 'N') || section.BeginDate is null
                || section.StartKilometer is null || section.EndKilometer is null
                || section.ParallelPosition is not ("L" or "R") || section.HectoLetter is not null
                || paths.Length != 1 || section.Paths.Length != 1)
                return match;

            budget.Token.ThrowIfCancellationRequested();
            var pointQuery = GetOrStart(hectopoints, "hectopunten",
                FormattableString.Invariant($"wvk_id={sectionId}"), ReadHectopoint);
            if (pointQuery is not null && await pointQuery.WaitAsync(budget.Token) is { } points
                && NwbChainage.Estimate(paths, section, points) is { } range)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return match with { EstimatedFromKm = range.FromKm, EstimatedToKm = range.ToKm };
            }

            cancellationToken.ThrowIfCancellationRequested();
            return match;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return match;
        }
    }

    private Task<T[]?>? GetOrStart<T>(Dictionary<string, CacheEntry<T>> cache, string collection,
        string query, Func<JsonElement, T> readFeature)
    {
        CacheEntry<T> entry;
        lock (gate)
        {
            var now = time.GetUtcNow();
            if (cache.TryGetValue(query, out var cached) && cached.ExpiresAt > now)
                return cached.Result.Task;
            if (now < retryAfter || activeQueries >= MaximumActiveQueries)
                return null;

            if (cache.Count >= MaximumEntriesPerCollection && !cache.ContainsKey(query))
            {
                // Pending queries expire at MaxValue, so only completed entries are evicted.
                var oldest = cache.MinBy(item => item.Value.ExpiresAt).Key;
                cache.Remove(oldest);
            }
            entry = new CacheEntry<T>();
            cache[query] = entry;
            activeQueries++;
        }

        // A request owns its own deadline. Canceling one waiter cannot cancel other players'
        // shared lookup or leave a partially downloaded result in the cache.
        _ = CompleteAsync(collection, query, readFeature, entry);
        return entry.Result.Task;
    }

    private async Task CompleteAsync<T>(string collection, string query,
        Func<JsonElement, T> readFeature, CacheEntry<T> entry)
    {
        T[]? result = null;
        var failed = false;
        using var budget = new CancellationTokenSource(QueryBudget);
        try
        {
            result = await ReadFeaturesAsync(collection, query, readFeature, budget.Token);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException
            or JsonException or OperationCanceledException)
        {
            failed = true;
        }
        finally
        {
            lock (gate)
            {
                var now = time.GetUtcNow();
                if (failed) retryAfter = now + OutageBackoff;
                entry.ExpiresAt = now + (result is null ? NegativeCacheDuration : CacheDuration);
                activeQueries--;
                entry.Result.TrySetResult(result);
            }
        }
    }

    private async Task<T[]?> ReadFeaturesAsync<T>(string collection, string query,
        Func<JsonElement, T> readFeature, CancellationToken cancellationToken)
    {
        var endpoint = new Uri(Endpoint + collection + "/items");
        var features = new List<T>();
        var featureIds = new HashSet<string>(StringComparer.Ordinal);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        for (var page = 0; page < MaximumPages; page++)
        {
            var uri = FormattableString.Invariant($"{endpoint}?f=json&limit={PageSize}&{query}");
            if (cursor is not null) uri += "&cursor=" + Uri.EscapeDataString(cursor);
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = await ReadPageAsync(response, cancellationToken);
            var root = document.RootElement;
            var items = Property(root, "features");
            if (String(root, "type") != "FeatureCollection" || items.ValueKind != JsonValueKind.Array
                || items.GetArrayLength() > PageSize || Integer(root, "numberReturned") != items.GetArrayLength())
                throw new InvalidDataException("Invalid NWB feature collection.");

            foreach (var feature in items.EnumerateArray())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (String(feature, "type") != "Feature" || String(feature, "id") is not { } id || !featureIds.Add(id))
                    throw new InvalidDataException("Invalid or duplicate NWB feature.");
                features.Add(readFeature(feature));
            }

            cursor = ReadCursor(root, endpoint);
            if (cursor is null)
            {
                var expected = Integer(root, "numberMatched");
                if (expected is { } total && total != features.Count)
                    throw new InvalidDataException("Incomplete NWB feature collection.");
                if (expected is null && items.GetArrayLength() == PageSize)
                    return null;
                return features.ToArray();
            }
            if (!cursors.Add(cursor) || items.GetArrayLength() == 0)
                throw new InvalidDataException("Invalid NWB pagination.");
        }

        // A partial candidate set can hide a parallel road and make a wrong match appear unique.
        return null;
    }

    private static async Task<JsonDocument> ReadPageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > MaximumPageBytes)
            throw new InvalidDataException("NWB response exceeds the size limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var bytes = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, cancellationToken);
            if (count == 0) return JsonDocument.Parse(bytes.GetBuffer().AsMemory(0, (int)bytes.Length));
            if (bytes.Length + count > MaximumPageBytes)
                throw new InvalidDataException("NWB response exceeds the size limit.");
            bytes.Write(buffer, 0, count);
        }
    }

    private static string? ReadCursor(JsonElement root, Uri endpoint)
    {
        var links = Property(root, "links");
        if (links.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Missing NWB pagination links.");

        string? cursor = null;
        foreach (var link in links.EnumerateArray())
        {
            if (String(link, "rel") != "next") continue;
            if (cursor is not null || String(link, "href") is not { } href
                || !Uri.TryCreate(href, UriKind.Absolute, out var next)
                || next.GetLeftPart(UriPartial.Path) != endpoint.AbsoluteUri
                || !QueryHelpers.ParseQuery(next.Query).TryGetValue("cursor", out var values)
                || values.Count != 1 || values[0] is not { Length: > 0 and <= 256 } value)
                throw new InvalidDataException("Invalid NWB pagination link.");

            cursor = value;
        }
        return cursor;
    }

    private static NwbRoadSection ReadRoad(JsonElement feature)
    {
        var properties = Property(feature, "properties");
        var geometry = Property(feature, "geometry");
        var coordinates = Property(geometry, "coordinates");
        var paths = String(geometry, "type") switch
        {
            "LineString" => new[] { ReadLine(coordinates) },
            "MultiLineString" when coordinates.ValueKind == JsonValueKind.Array && coordinates.GetArrayLength() > 0
                => coordinates.EnumerateArray().Select(ReadLine).ToArray(),
            _ => throw new InvalidDataException("Invalid NWB road geometry.")
        };
        return new NwbRoadSection(
            Integer(properties, "wvk_id") is > 0 and var id ? id : throw new InvalidDataException("Missing NWB section ID."),
            String(properties, "stt_naam"), ReadRoadNumber(properties), String(properties, "bst_code"), paths,
            StartJunction: Integer(properties, "jte_id_beg"), EndJunction: Integer(properties, "jte_id_end"),
            ParallelPosition: String(properties, "rpe_code"), HectoLetter: String(properties, "hecto_lttr"),
            BeginDate: Date(properties, "wvk_begdat"), StartKilometer: Number(properties, "beginkm"),
            EndKilometer: Number(properties, "eindkm"));
    }

    private static string? ReadRoadNumber(JsonElement properties)
    {
        // The formal wegnummer can be an administrative code like 016. The number used
        // with the hectometer system or an explicit route designation can identify A16.
        if (String(properties, "wegnr_hmp") is { Length: >= 2 and <= 5 } number
            && number[0] is 'A' or 'N' && number[1] != '0' && number.Skip(1).All(char.IsAsciiDigit))
            return number;

        string? european = null;
        foreach (var suffix in new[] { "", "2", "3", "4" })
        {
            var letter = String(properties, "routeltr" + suffix);
            if (letter is not ("A" or "N" or "E") || Integer(properties, "routenr" + suffix) is not (> 0 and <= 9999 and var route))
                continue;
            var label = FormattableString.Invariant($"{letter}{route}");
            if (letter != "E") return label;
            european ??= label;
        }
        return european;
    }

    private static NwbHectopoint ReadHectopoint(JsonElement feature)
    {
        var properties = Property(feature, "properties");
        var geometry = Property(feature, "geometry");
        var coordinates = Property(geometry, "coordinates");
        var coordinate = String(geometry, "type") switch
        {
            "Point" => ReadCoordinate(coordinates),
            "MultiPoint" when coordinates.ValueKind == JsonValueKind.Array && coordinates.GetArrayLength() == 1
                => ReadCoordinate(coordinates[0]),
            _ => throw new InvalidDataException("Invalid NWB hectopoint geometry.")
        };
        if (Integer(properties, "wvk_id") is not (> 0 and var sectionId)
            || Number(properties, "afstand") is not (>= 0 and var offset)
            || Integer(properties, "hectomtrng") is not (>= 0 and <= int.MaxValue and var marker))
            throw new InvalidDataException("Invalid NWB hectopoint properties.");
        return new(sectionId, Date(properties, "wvk_begdat"), offset, (int)marker,
            String(properties, "zijde") ?? "", String(properties, "hecto_lttr"), coordinate);
    }

    private static NwbCoordinate[] ReadLine(JsonElement coordinates) =>
        coordinates.ValueKind == JsonValueKind.Array && coordinates.GetArrayLength() is >= 2 and <= 4096
            ? coordinates.EnumerateArray().Select(ReadCoordinate).ToArray()
            : throw new InvalidDataException("Invalid NWB line coordinates.");

    private static NwbCoordinate ReadCoordinate(JsonElement pair)
    {
        // GeoJSON default CRS84 uses longitude before latitude.
        if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() is < 2 or > 3
            || ReadNumber(pair[0]) is not (>= -180 and <= 180 and var longitude)
            || ReadNumber(pair[1]) is not (>= -90 and <= 90 and var latitude))
            throw new InvalidDataException("Invalid NWB coordinate.");
        return new(latitude, longitude);
    }

    private static string? BoundingBox(NwbCoordinate[][] paths)
    {
        if (paths is not [var line] || line.Length is < 2 or > 256) return null;
        var south = double.PositiveInfinity;
        var north = double.NegativeInfinity;
        var west = double.PositiveInfinity;
        var east = double.NegativeInfinity;
        foreach (var coordinate in line)
        {
            if (coordinate.Latitude is not (>= 50 and <= 54) || coordinate.Longitude is not (>= 2 and <= 8))
                return null;
            south = Math.Min(south, coordinate.Latitude);
            north = Math.Max(north, coordinate.Latitude);
            west = Math.Min(west, coordinate.Longitude);
            east = Math.Max(east, coordinate.Longitude);
        }

        if (north - south > 0.012 || east - west > 0.02) return null;
        // Include neighbouring roads in the candidate set. Round outwards so nearly
        // identical geometry can reuse cached road data.
        const double padding = 0.0008;
        west = Math.Floor((west - padding) * 1000) / 1000;
        south = Math.Floor((south - padding) * 1000) / 1000;
        east = Math.Ceiling((east + padding) * 1000) / 1000;
        north = Math.Ceiling((north + padding) * 1000) / 1000;
        return FormattableString.Invariant($"{west:F3},{south:F3},{east:F3},{north:F3}");
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string? String(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } property
        && property.GetString()?.Trim() is { Length: > 0 and <= 256 } value
        && value != "#" && !value.Any(char.IsControl) ? value : null;

    private static long? Integer(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.Number } property && property.TryGetInt64(out var value) ? value : null;

    private static double? Number(JsonElement element, string name) => ReadNumber(Property(element, name));

    private static double? ReadNumber(JsonElement property) =>
        property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var value) && double.IsFinite(value) ? value : null;

    private static DateOnly? Date(JsonElement element, string name) =>
        DateTimeOffset.TryParse(String(element, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? DateOnly.FromDateTime(date.DateTime) : null;

    private sealed class CacheEntry<T>
    {
        public DateTimeOffset ExpiresAt { get; set; } = DateTimeOffset.MaxValue;
        public TaskCompletionSource<T[]?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
