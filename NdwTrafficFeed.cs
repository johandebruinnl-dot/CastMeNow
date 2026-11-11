using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

internal sealed class NdwTrafficFeed(HttpClient client, TimeProvider? clock = null, NdwVildLookup? vild = null, bool dutch = false,
    NwbRoadLookup? nwb = null)
{
    private const string Endpoint = "https://opendata.ndw.nu/actueel_beeld.xml.gz";
    private const int MaxCompressedBytes = 2 * 1024 * 1024;
    private const int MaxXmlCharacters = 16 * 1024 * 1024;
    private const double NearbyKm = 12;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaximumAge = TimeSpan.FromMinutes(5);
    private static readonly XNamespace Container = "http://datex2.eu/schema/3/messageContainer";
    private static readonly XNamespace Common = "http://datex2.eu/schema/3/common";
    private static readonly XNamespace Situation = "http://datex2.eu/schema/3/situation";
    private static readonly XNamespace Location = "http://datex2.eu/schema/3/locationReferencing";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private Snapshot? snapshot;
    private DateTimeOffset nextRefreshAt;

    public async Task<LocalTraffic?> GetAsync(double latitude, double longitude, CancellationToken cancellationToken)
    {
        Snapshot? available;
        await refreshGate.WaitAsync(cancellationToken);
        try
        {
            var now = time.GetUtcNow();
            if (now >= nextRefreshAt)
            {
                nextRefreshAt = now + RefreshInterval;
                var latest = await FetchAsync(cancellationToken);
                if (latest is not null && (snapshot is null || latest.PublishedAt >= snapshot.PublishedAt))
                    snapshot = latest;
            }
            available = snapshot;
        }
        finally
        {
            refreshGate.Release();
        }

        var displayTime = time.GetUtcNow();
        if (available is null || available.PublishedAt + MaximumAge <= displayTime)
            return null;

        var selected = available.Records.Where(record => record.ActiveUntil > displayTime)
            .Select(record => (Record: record, Distance: DistanceKm(record.Paths, latitude, longitude)))
            .Where(item => item.Distance <= NearbyKm)
            .OrderBy(item => item.Record.Severity).ThenBy(item => item.Distance)
            .DistinctBy(item => item.Record.SituationNumber).Take(3).ToArray();
        var expiresAt = selected.Select(item => item.Record.ActiveUntil)
            .Append(available.PublishedAt + MaximumAge).Min();
        var incidents = await Task.WhenAll(selected.Select(item => DescribeIncident(item.Record, item.Distance, cancellationToken)));
        if (expiresAt <= time.GetUtcNow()) return null;
        return new LocalTraffic("NDW", available.FetchedAt, expiresAt, incidents);
    }

    private async Task<LocalTrafficIncident> DescribeIncident(TrafficRecord record, double distance, CancellationToken cancellationToken)
    {
        if (record.Road is not null)
            return new(record.Description, record.Road, null, record.Category, record.KilometerMarker);

        if (record.GeometryOnly && nwb is not null && await nwb.MatchAsync(record.Paths, cancellationToken) is { } estimate)
            return new(record.Description, FormatEstimatedRoad(estimate), null, record.Category);

        return new($"{record.Description} ({FormatDistance(distance)})", null, null, record.Category);
    }

    private string FormatEstimatedRoad(NwbRoadMatch estimate)
    {
        var qualifier = dutch ? "geschat" : "estimated";
        if (estimate.EstimatedFromKm is not { } from || estimate.EstimatedToKm is not { } to)
            return $"{estimate.Label} ({qualifier})";

        // This display label also reaches installed players that already relay the road field.
        var format = dutch ? CultureInfo.GetCultureInfo("nl-NL") : CultureInfo.InvariantCulture;
        var start = from.ToString("F1", format);
        var end = to.ToString("F1", format);
        return $"{estimate.Label} ({qualifier} km {start}–{end})";
    }

    private async Task<Snapshot?> FetchAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(Endpoint, cancellationToken);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxCompressedBytes)
                return null;
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            if (body.CanSeek && body.Length > MaxCompressedBytes) return null;

            await using var decompressed = new GZipStream(body, CompressionMode.Decompress);
            using var reader = XmlReader.Create(decompressed, new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxXmlCharacters
            });
            var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
            return Parse(document, time.GetUtcNow());
        }
        catch (Exception error) when (error is HttpRequestException or XmlException or IOException or InvalidDataException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    private Snapshot? Parse(XDocument document, DateTimeOffset now)
    {
        if (document.Root is not { } root || root.Name != Container + "messageContainer"
            || (string?)root.Attribute("modelBaseVersion") != "3"
            || root.Element(Container + "payload") is not { } payload
            || TypeName(payload) != "SituationPublication"
            || Timestamp(payload.Element(Common + "publicationTime")) is not { } publishedAt
            || publishedAt > now.AddMinutes(1) || publishedAt + MaximumAge <= now)
            return null;

        var records = new List<TrafficRecord>();
        var locationRecognized = false;
        var situationNumber = 0;
        foreach (var situation in payload.Elements(Situation + "situation"))
        {
            situationNumber++;
            foreach (var record in situation.Elements(Situation + "situationRecord"))
            {
                var location = record.Element(Situation + "locationReference");
                if (location is null) continue;
                var paths = ReadPaths(location);
                if (paths.Length == 0) continue;
                locationRecognized = true;
                if (ActiveUntil(record, now) is not { } activeUntil || Classify(record) is not { } category)
                    continue;
                var explicitRoads = location.Descendants(Location + "roadNumber")
                    .Select(value => value.Value.Trim()).Where(value => value.Length is > 0 and <= 40)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var explicitRoad = explicitRoads.FirstOrDefault();
                var referenced = vild?.Resolve(location, dutch) ?? default;
                var road = explicitRoad ?? referenced.Road;
                var consistentRoad = explicitRoads.Length <= 1 && (explicitRoad is null || referenced.Road is null
                    || string.Equals(explicitRoad, referenced.Road, StringComparison.OrdinalIgnoreCase));
                var carriageways = location.Descendants().Where(element => element.Name == Location + "supplementaryPositionalDescription"
                    || element.Name == Location + "secondarySupplementaryDescription")
                    .SelectMany(element => element.Elements(Location + "carriageway").Elements(Location + "carriageway"))
                    .Select(element => element.Value).Distinct(StringComparer.Ordinal).ToArray();
                // VILD's point hectometers describe the main route, not a parallel carriageway or a ramp.
                var marker = consistentRoad && carriageways.All(value => value == "mainCarriageway")
                    ? referenced.KilometerMarker : null;
                var detail = road is not null && consistentRoad ? LocationDetail(referenced.LocationDetail, carriageways) : null;
                var description = detail is null ? category.Description : $"{category.Description} ({detail})";
                var geometryOnly = road is null && paths is [{ Length: >= 2 }]
                    && location.Descendants().All(element => element.Name.Namespace == Location
                        && element.Name.LocalName is "locationContainedInItinerary" or "location" or "gmlLineString" or "posList");
                records.Add(new(situationNumber, description, road, marker,
                    category.Name, category.Severity, activeUntil, paths, geometryOnly));
            }
        }

        // Avoid reporting an empty neighbourhood when the provider changes its location format.
        return situationNumber > 0 && !locationRecognized ? null : new Snapshot(publishedAt, now, records);
    }

    private string? LocationDetail(string? namedAnchor, string[] carriageways)
    {
        var carriageway = carriageways is [var value] ? value switch
        {
            "exitSlipRoad" => dutch ? "afrit" : "exit ramp",
            "entrySlipRoad" => dutch ? "oprit" : "entry ramp",
            "slipRoads" => dutch ? "op- en afritten" : "ramps",
            "connectingCarriageway" => dutch ? "verbindingsweg" : "connector",
            "leftHandParallelCarriageway" or "parallelCarriageway" or "rightHandParallelCarriageway" =>
                dutch ? "parallelrijbaan" : "parallel carriageway",
            _ => null
        } : null;
        return carriageway is null || namedAnchor is null ? carriageway ?? namedAnchor : $"{carriageway} {namedAnchor}";
    }

    private static DateTimeOffset? ActiveUntil(XElement record, DateTimeOffset now)
    {
        var action = (string?)record.Element(Situation + "operatorActionStatus");
        if (action is not (null or "implemented" or "terminationRequested")) return null;
        var validity = record.Element(Situation + "validity");
        var status = (string?)validity?.Element(Common + "validityStatus");
        if (status is not ("active" or "definedByValidityTimeSpec")) return null;
        var specification = validity?.Element(Common + "validityTimeSpecification");
        if (specification is null) return status == "active" ? DateTimeOffset.MaxValue : null;
        var start = Timestamp(specification.Element(Common + "overallStartTime"));
        var endValue = specification.Element(Common + "overallEndTime");
        var parsedEnd = Timestamp(endValue);
        if (endValue is not null && parsedEnd is null) return null;
        var end = parsedEnd ?? DateTimeOffset.MaxValue;
        if (start is null || start > now || end <= now || specification.Elements(Common + "exceptionPeriod").Any())
            return null;

        var periods = specification.Elements(Common + "validPeriod").ToArray();
        if (periods.Length == 0) return end;
        foreach (var period in periods)
        {
            if (period.Elements().Any(item => item.Name != Common + "startOfPeriod" && item.Name != Common + "endOfPeriod"))
                continue;
            var periodStart = Timestamp(period.Element(Common + "startOfPeriod"));
            var periodEndValue = period.Element(Common + "endOfPeriod");
            var parsedPeriodEnd = Timestamp(periodEndValue);
            if (periodEndValue is not null && parsedPeriodEnd is null) continue;
            var periodEnd = parsedPeriodEnd ?? end;
            if (periodStart <= now && periodEnd > now) return periodEnd < end ? periodEnd : end;
        }
        return null;
    }

    private (string Description, string Name, int Severity)? Classify(XElement record)
    {
        var closure = (string?)record.Element(Situation + "roadOrCarriagewayOrLaneManagementType");
        return closure switch
        {
            "roadClosed" => (dutch ? "Weg afgesloten" : "Road closure", "roadClosed", 0),
            "carriagewayClosures" => (dutch ? "Rijbaan afgesloten" : "Carriageway closure", "roadClosed", 0),
            "laneClosures" => (dutch ? "Rijstrookafsluiting" : "Lane closure", "laneClosed", 3),
            _ => TypeName(record) switch
            {
                "Accident" => (dutch ? "Gemeld ongeval" : "Reported accident", "accident", 1),
                "VehicleObstruction" => (dutch ? "Hinder door een voertuig" : "Vehicle obstructing traffic", "obstruction", 2),
                "GeneralObstruction" or "AnimalPresenceObstruction" =>
                    (dutch ? "Gemeld obstakel op de weg" : "Reported road obstruction", "obstruction", 2),
                "AbnormalTraffic" => (dutch ? "Gemelde file" : "Reported congestion", "jam", 3),
                "ConstructionWorks" or "MaintenanceWorks" => (dutch ? "Wegwerkzaamheden" : "Roadworks", "roadWorks", 4),
                _ => null
            }
        };
    }

    private static NwbCoordinate[][] ReadPaths(XElement location)
    {
        var paths = new List<NwbCoordinate[]>();
        foreach (var latitude in location.Descendants(Location + "latitude"))
        {
            if (ReadCoordinate(latitude.Value, (string?)latitude.Parent?.Element(Location + "longitude")) is { } point)
                paths.Add([point]);
        }

        foreach (var line in location.Descendants(Location + "gmlLineString"))
        {
            var crs = (string?)line.Attribute("srsName");
            if (crs is not (null or "WGS 84" or "EPSG:4326" or "urn:ogc:def:crs:EPSG::4326"
                or "http://www.opengis.net/def/crs/EPSG/0/4326")) continue;
            var dimensions = (string?)line.Attribute("srsDimension") switch { null or "2" => 2, "3" => 3, _ => 0 };
            var values = ((string?)line.Element(Location + "posList"))?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (dimensions == 0 || values is null || values.Length < dimensions * 2 || values.Length % dimensions != 0)
                continue;

            // NDW's WGS 84 and EPSG:4326 line strings use latitude before longitude.
            var path = new List<NwbCoordinate>(values.Length / dimensions);
            for (var index = 0; index < values.Length; index += dimensions)
            {
                if (ReadCoordinate(values[index], values[index + 1]) is not { } point) break;
                path.Add(point);
            }
            if (path.Count == values.Length / dimensions) paths.Add(path.ToArray());
        }
        return paths.ToArray();
    }

    private static NwbCoordinate? ReadCoordinate(string? latitude, string? longitude) =>
        double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
        && double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
        && lat is >= 50 and <= 54 && lon is >= 2 and <= 8 ? new(lat, lon) : null;

    private static double DistanceKm(NwbCoordinate[][] paths, double latitude, double longitude)
    {
        var kmPerLongitude = 111.32 * Math.Cos(latitude * Math.PI / 180);
        var nearestSquared = double.PositiveInfinity;
        foreach (var path in paths)
        {
            var start = Project(path[0]);
            nearestSquared = Math.Min(nearestSquared, start.X * start.X + start.Y * start.Y);
            foreach (var point in path.AsSpan(1))
            {
                var end = Project(point);
                var dx = end.X - start.X;
                var dy = end.Y - start.Y;
                var lengthSquared = dx * dx + dy * dy;
                var fraction = lengthSquared == 0 ? 0 : Math.Clamp(-(start.X * dx + start.Y * dy) / lengthSquared, 0, 1);
                var x = start.X + fraction * dx;
                var y = start.Y + fraction * dy;
                nearestSquared = Math.Min(nearestSquared, x * x + y * y);
                start = end;
            }
        }
        return Math.Sqrt(nearestSquared);

        (double X, double Y) Project(NwbCoordinate point) =>
            ((point.Longitude - longitude) * kmPerLongitude, (point.Latitude - latitude) * 110.574);
    }

    private string FormatDistance(double distance) => dutch
        ? distance < 1 ? "op minder dan 1 km afstand" : FormattableString.Invariant($"op {distance:F0} km afstand")
        : distance < 1 ? "less than 1 km away" : FormattableString.Invariant($"{distance:F0} km away");

    private static string? TypeName(XElement value) => ((string?)value.Attribute(Xsi + "type"))?.Split(':')[^1];

    private static DateTimeOffset? Timestamp(XElement? value) =>
        DateTimeOffset.TryParse(value?.Value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp) ? timestamp : null;

    private sealed record TrafficRecord(int SituationNumber, string Description, string? Road, double? KilometerMarker,
        string Category, int Severity, DateTimeOffset ActiveUntil, NwbCoordinate[][] Paths, bool GeometryOnly);
    private sealed record Snapshot(DateTimeOffset PublishedAt, DateTimeOffset FetchedAt, List<TrafficRecord> Records);
}
