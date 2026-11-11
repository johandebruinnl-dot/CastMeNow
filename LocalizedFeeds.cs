using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Mail;
using System.Text.Json;

internal sealed class LocalizedFeeds
{
    private static readonly HttpClient WeatherHttp = CreateClient(allowRedirects: true);
    private static readonly HttpClient TrafficHttp = CreateClient(allowRedirects: false);
    private static readonly TimeSpan WeatherRequestInterval = TimeSpan.FromHours(3);
    private static readonly TimeSpan WeatherDisplayLifetime = TimeSpan.FromHours(6);
    private static readonly TimeSpan HourlyForecastWindow = TimeSpan.FromHours(6);
    private static readonly TimeSpan TrafficDisplayLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeZoneInfo ForecastTimeZone = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Amsterdam");

    private readonly ConcurrentDictionary<string, Lazy<Dictionary<string, PostalLocation>>> locations = new();
    private readonly ConcurrentDictionary<string, WeatherSlot> weatherCache = new();
    private readonly string postalDirectory;
    private readonly string weatherCacheDirectory;
    private readonly string? weatherContact;
    private readonly string? trafficKey;
    private readonly HttpClient weatherHttp;
    private readonly HttpClient trafficHttp;
    private readonly NdwTrafficFeed? ndwTraffic;

    public LocalizedFeeds(IConfiguration configuration, string dataDirectory, HttpClient? httpClient = null)
    {
        postalDirectory = configuration["LocalizedFeeds:PostalDataDirectory"] is { Length: > 0 } postalPath
            ? Path.GetFullPath(postalPath, Path.GetFullPath(dataDirectory))
            : Path.Combine(dataDirectory, "PostalCodes");
        weatherCacheDirectory = Path.Combine(dataDirectory, "WeatherCache");
        var contact = configuration["LocalizedFeeds:MetNorway:Contact"]?.Trim();
        if (IsOperatorContact(contact)) weatherContact = contact;
        var key = configuration["LocalizedFeeds:TomTom:ApiKey"]?.Trim();
        if (bool.TryParse(configuration["LocalizedFeeds:TomTom:Enabled"], out var enabled) && enabled
            && key is { Length: > 0 and <= 256 } && key.All(value => char.IsAsciiLetterOrDigit(value) || value is '-' or '_'))
        {
            trafficKey = key;
        }
        weatherHttp = httpClient ?? WeatherHttp;
        trafficHttp = httpClient ?? TrafficHttp;
        if (bool.TryParse(configuration["LocalizedFeeds:Ndw:Enabled"], out var ndwEnabled) && ndwEnabled)
            ndwTraffic = new NdwTrafficFeed(trafficHttp, vild: new NdwVildLookup(Path.Combine(dataDirectory, "Vild")),
                dutch: true, nwb: new NwbRoadLookup(trafficHttp));
    }

    public async Task<LocalizedFeedSnapshot> GetAsync(string? country, string? postalCode,
        CancellationToken cancellationToken = default, bool includeWeather = true, bool includeTraffic = true)
    {
        country = country?.Trim().ToUpperInvariant();
        var code = NormalizePostalCode(postalCode ?? "");
        if (country is not ("NL" or "BE" or "FR") || !IsPostalCode(country, code))
            return new(null, null, null);

        var countryIndex = locations.GetOrAdd(country, name => new Lazy<Dictionary<string, PostalLocation>>(() => LoadLocations(name)));
        if (!countryIndex.Value.TryGetValue(code, out var location))
            return new(null, null, null);

        var weather = includeWeather && weatherContact is not null
            ? GetWeatherAsync(location, cancellationToken) : Task.FromResult<LocalWeather?>(null);
        var traffic = includeTraffic ? GetTrafficAsync(country, location, cancellationToken) : Task.FromResult<LocalTraffic?>(null);
        await Task.WhenAll(weather, traffic);
        return new(location.Name, await weather, await traffic);
    }

    private Dictionary<string, PostalLocation> LoadLocations(string country)
    {
        var name = country == "NL" ? "NL_full" : country;
        var archive = Path.Combine(postalDirectory, country == "NL" ? "NL_full.csv.zip" : country + ".zip");
        var index = new Dictionary<string, PostalLocation>(StringComparer.Ordinal);
        if (!File.Exists(archive)) return index;

        try
        {
            using var zip = ZipFile.OpenRead(archive);
            var entry = zip.GetEntry(name + ".txt");
            if (entry is null) return index;
            using var reader = new StreamReader(entry.Open());
            while (reader.ReadLine() is { } line)
            {
                var fields = line.Split('\t');
                if (fields.Length < 12 || fields[0] != country
                    || !double.TryParse(fields[9], NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude)
                    || !double.TryParse(fields[10], NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude)
                    || !double.IsFinite(latitude) || !double.IsFinite(longitude)
                    || latitude is < -90 or > 90 || longitude is < -180 or > 180)
                    continue;

                var code = NormalizePostalCode(fields[1]);
                if (!IsPostalCode(country, code)) continue;
                int.TryParse(fields[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out var accuracy);
                if (!index.TryGetValue(code, out var existing) || accuracy > existing.Accuracy)
                    index[code] = new PostalLocation(fields[2].Trim(), latitude, longitude, accuracy);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            index.Clear();
        }
        return index;
    }

    private async Task<LocalWeather?> GetWeatherAsync(PostalLocation location, CancellationToken cancellationToken)
    {
        var latitude = Math.Truncate(location.Latitude * 10000) / 10000;
        var longitude = Math.Truncate(location.Longitude * 10000) / 10000;
        var coordinates = FormattableString.Invariant($"{latitude:F4}_{longitude:F4}");
        var slot = weatherCache.GetOrAdd(coordinates, value => new WeatherSlot(
            Path.Combine(weatherCacheDirectory, value + ".json")));

        await slot.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var cached = slot.Cache;
            if (cached is null || cached.NextRequestAt <= now)
            {
                var nextRequestAt = now + WeatherRequestInterval;
                // Record the request window before contacting MET Norway, including across restarts.
                cached = new WeatherCacheEntry(cached?.FetchedAt, cached?.LastModified, nextRequestAt, cached?.Points ?? [],
                    cached?.HasExtendedForecast ?? false);
                slot.Save(cached);
                try
                {
                    var endpoint = FormattableString.Invariant(
                        $"https://api.met.no/weatherapi/locationforecast/2.0/compact?lat={latitude:F4}&lon={longitude:F4}");
                    using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
                    request.Headers.TryAddWithoutValidation("User-Agent", $"CastMeNow/1.1 ({weatherContact})");
                    // A prior version retained only eight hours. Refresh it in full at its next permitted request.
                    if (cached.HasExtendedForecast) request.Headers.IfModifiedSince = cached.LastModified;
                    using var response = await weatherHttp.SendAsync(request, cancellationToken);
                    var fetchedAt = DateTimeOffset.UtcNow;
                    nextRequestAt = fetchedAt + WeatherRequestInterval;
                    if (response.Content.Headers.Expires is { } expiry && expiry > nextRequestAt)
                        nextRequestAt = expiry;
                    if (response.Headers.RetryAfter is { } retryAfter)
                    {
                        var retryAt = retryAfter.Date ?? (fetchedAt + (retryAfter.Delta ?? TimeSpan.Zero));
                        if (retryAt > nextRequestAt) nextRequestAt = retryAt;
                    }
                    cached = cached with { NextRequestAt = nextRequestAt };
                    if (response.StatusCode == HttpStatusCode.NotModified && cached.Points.Length > 0)
                    {
                        cached = cached with { FetchedAt = fetchedAt };
                    }
                    else if (response.IsSuccessStatusCode)
                    {
                        using var document = await ReadJsonAsync(response, cancellationToken);
                        var points = ReadWeatherPoints(document.RootElement, fetchedAt);
                        if (points.Length > 0)
                            cached = new WeatherCacheEntry(fetchedAt, response.Content.Headers.LastModified, nextRequestAt, points,
                                HasExtendedForecast: true);
                    }
                }
                catch (Exception error) when (IsFeedFailure(error, cancellationToken))
                {
                    // The existing forecast remains usable until it expires.
                }
                slot.Save(cached);
            }

            now = DateTimeOffset.UtcNow;
            if (cached.FetchedAt is not { } fetched) return null;
            var expiresAt = fetched + WeatherDisplayLifetime;
            if (expiresAt <= now) return null;
            var point = cached.Points.LastOrDefault(value => value.ValidAt <= now) ?? cached.Points.FirstOrDefault();
            if (point?.ValidAt < now.AddHours(-1)) return null;
            return point is null ? null : new LocalWeather("Forecast adapted from MET Norway", fetched, point.ValidAt,
                expiresAt, point.TemperatureC, point.Condition, point.PrecipitationMm, point.WindKph,
                cached.HasExtendedForecast ? ReadDailyForecast(cached.Points, now) : [],
                ReadHourlyForecast(cached.Points, now, expiresAt));
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    private static WeatherPoint[] ReadWeatherPoints(JsonElement root, DateTimeOffset fetchedAt)
    {
        var points = new List<WeatherPoint>();
        foreach (var item in Items(Property(Property(root, "properties"), "timeseries")))
        {
            if (!DateTimeOffset.TryParse(String(Property(item, "time")), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var validAt)
                || validAt < fetchedAt.AddHours(-1) || validAt > fetchedAt.AddDays(7))
                continue;

            var data = Property(item, "data");
            var instant = Property(Property(data, "instant"), "details");
            if (Number(Property(instant, "air_temperature")) is not { } temperature) continue;
            var hour = Property(data, "next_1_hours");
            var symbol = String(Property(Property(hour, "summary"), "symbol_code"))
                ?? String(Property(Property(Property(data, "next_6_hours"), "summary"), "symbol_code"));
            var precipitation = Number(Property(Property(hour, "details"), "precipitation_amount"));
            var wind = Number(Property(instant, "wind_speed")) * 3.6;
            points.Add(new WeatherPoint(validAt, temperature, WeatherCondition(symbol), precipitation, wind));
        }
        return points.OrderBy(point => point.ValidAt).ToArray();
    }

    private static LocalWeatherHour[] ReadHourlyForecast(WeatherPoint[] points, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        // A player can retain this response until expiry, so include the hours it will need by then.
        var lastHour = expiresAt + HourlyForecastWindow;
        return points.Where(point => point.ValidAt > now && point.ValidAt <= lastHour)
            .Select(point => new LocalWeatherHour(point.ValidAt, point.TemperatureC, point.Condition))
            .ToArray();
    }

    private static LocalWeatherDay[] ReadDailyForecast(WeatherPoint[] points, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, ForecastTimeZone).DateTime);
        var finalDay = today.AddDays(5);
        return points.Select(point => (Point: point, Local: TimeZoneInfo.ConvertTime(point.ValidAt, ForecastTimeZone)))
            .GroupBy(value => DateOnly.FromDateTime(value.Local.DateTime))
            .Where(day => day.Key > today && day.Key <= finalDay
                && day.Any(value => value.Local.Hour <= 6) && day.Any(value => value.Local.Hour >= 18))
            .Select(day => new LocalWeatherDay(day.Key, day.Min(value => value.Point.TemperatureC),
                day.Max(value => value.Point.TemperatureC), day
                    .Where(value => value.Local.Hour is >= 6 and < 18 && value.Point.Condition is not null)
                    .OrderBy(value => Math.Abs((value.Local.TimeOfDay - TimeSpan.FromHours(12)).TotalMinutes))
                    .Select(value => value.Point.Condition).FirstOrDefault()))
            .ToArray();
    }

    private Task<LocalTraffic?> GetTrafficAsync(string country, PostalLocation location, CancellationToken cancellationToken)
    {
        if (country == "NL" && ndwTraffic is not null)
            return ndwTraffic.GetAsync(location.Latitude, location.Longitude, cancellationToken);
        return trafficKey is not null
            ? GetTomTomTrafficAsync(location, country == "NL", cancellationToken) : Task.FromResult<LocalTraffic?>(null);
    }

    private async Task<LocalTraffic?> GetTomTomTrafficAsync(PostalLocation location, bool dutch, CancellationToken cancellationToken)
    {
        const double latitudeOffset = 0.108;
        var longitudeOffset = latitudeOffset / Math.Cos(location.Latitude * Math.PI / 180);
        var bounds = FormattableString.Invariant(
            $"{location.Longitude - longitudeOffset:F4},{location.Latitude - latitudeOffset:F4},{location.Longitude + longitudeOffset:F4},{location.Latitude + latitudeOffset:F4}");
        var endpoint = "https://api.tomtom.com/maps/orbis/traffic/incidents/details?apiVersion=2&timeValidity=present&bbox=" + bounds;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Add("TomTom-Api-Key", trafficKey);
            request.Headers.Add("TomTom-Api-Version", "2");
            if (dutch) request.Headers.Add("Accept-Language", "nl-NL");
            request.Headers.Add("Attributes", "incidents(properties(iconCategory,events(description),delayInSeconds,roadNumbers,from,to))");
            using var response = await trafficHttp.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            using var document = await ReadJsonAsync(response, cancellationToken);
            var incidents = Property(document.RootElement, "incidents");
            if (incidents.ValueKind != JsonValueKind.Array) return null;

            var selected = Items(incidents).Select(ReadTrafficIncident).OfType<LocalTrafficIncident>()
                .OrderByDescending(incident => incident.Category == "roadClosed")
                .ThenByDescending(incident => incident.DelayMinutes)
                .Take(3).ToArray();
            var now = DateTimeOffset.UtcNow;
            var maxAge = response.Headers.CacheControl?.MaxAge?.TotalSeconds ?? 0;
            var age = response.Headers.Age?.TotalSeconds ?? 0;
            var lifetime = response.Headers.CacheControl is { NoStore: true } or { NoCache: true } ? 0 : maxAge - age;
            var expiry = now + TimeSpan.FromSeconds(Math.Clamp(lifetime, 0, TrafficDisplayLifetime.TotalSeconds));
            // Traffic is fetched per request. A shared or persistent traffic cache requires separate permission.
            return new LocalTraffic("TomTom", now, expiry, selected);
        }
        catch (Exception error) when (IsFeedFailure(error, cancellationToken))
        {
            return null;
        }
    }

    private static LocalTrafficIncident? ReadTrafficIncident(JsonElement incident)
    {
        var details = Property(incident, "properties");
        var category = String(Property(details, "iconCategory"));
        var description = Items(Property(details, "events")).Select(value => String(Property(value, "description")))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        if (description is null) return null;
        var roads = string.Join(", ", Items(Property(details, "roadNumbers")).Select(String)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Take(2));
        var road = roads.Length == 0
            ? string.Join(" → ", new[] { String(Property(details, "from")), String(Property(details, "to")) }
                .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct())
            : roads;
        var delay = Number(Property(details, "delayInSeconds"));
        var minutes = delay is > 0 and <= int.MaxValue ? (int?)Math.Ceiling(delay.Value / 60) : null;
        return new LocalTrafficIncident(description, road.Length == 0 ? null : road, minutes, category);
    }

    private static string? WeatherCondition(string? symbol)
    {
        var code = symbol?.Split('_', 2)[0];
        return code switch
        {
            "clearsky" => "Clear",
            "fair" => "Mostly clear",
            "partlycloudy" => "Partly cloudy",
            "cloudy" => "Cloudy",
            "fog" => "Fog",
            _ when code?.Contains("thunder", StringComparison.Ordinal) == true => "Thunderstorms",
            _ when code?.Contains("sleet", StringComparison.Ordinal) == true => "Sleet",
            _ when code?.Contains("snow", StringComparison.Ordinal) == true => "Snow",
            _ when code?.Contains("rain", StringComparison.Ordinal) == true => "Rain",
            _ => null
        };
    }

    private static string NormalizePostalCode(string value) =>
        new string(value.Where(character => !char.IsWhiteSpace(character)).ToArray()).ToUpperInvariant();

    private static bool IsPostalCode(string country, string code) => country switch
    {
        "NL" => code.Length == 6 && code[..4].All(char.IsAsciiDigit) && code[4..].All(char.IsAsciiLetter),
        "BE" => code.Length == 4 && code.All(char.IsAsciiDigit),
        "FR" => code.Length == 5 && code.All(char.IsAsciiDigit),
        _ => false
    };

    private static bool IsOperatorContact(string? contact)
    {
        if (contact is not { Length: > 0 and <= 240 } || contact.Any(char.IsWhiteSpace)
            || contact.Any(character => char.IsControl(character) || character is '(' or ')' or '\\'))
            return false;
        return (MailAddress.TryCreate(contact, out var email) && email.Address == contact)
            || (Uri.TryCreate(contact, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                && uri.Host.Length > 0 && uri.UserInfo.Length == 0);
    }

    private static HttpClient CreateClient(bool allowRedirects) =>
        new(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = allowRedirects,
            UseCookies = false
        })
        {
            Timeout = TimeSpan.FromSeconds(8),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };

    private static bool IsFeedFailure(Exception error, CancellationToken cancellationToken) =>
        error is HttpRequestException or JsonException or IOException
        || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? property : default;

    private static IEnumerable<JsonElement> Items(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static string? String(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;

    private sealed record PostalLocation(string Name, double Latitude, double Longitude, int Accuracy);
    private sealed record WeatherPoint(DateTimeOffset ValidAt, double TemperatureC, string? Condition,
        double? PrecipitationMm, double? WindKph);
    private sealed record WeatherCacheEntry(DateTimeOffset? FetchedAt, DateTimeOffset? LastModified,
        DateTimeOffset NextRequestAt, WeatherPoint[] Points, bool HasExtendedForecast = false);

    private sealed class WeatherSlot(string path)
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public WeatherCacheEntry? Cache { get; private set; } = Read(path);

        public void Save(WeatherCacheEntry value)
        {
            Cache = value;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                JsonStateFile.Write(path, value);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Keep the in-memory request interval if the optional disk cache is unavailable.
            }
        }

        private static WeatherCacheEntry? Read(string path)
        {
            try
            {
                var cached = File.Exists(path) ? JsonStateFile.Read<WeatherCacheEntry>(path) : null;
                return cached?.Points is not null ? cached : null;
            }
            catch (Exception error) when (error is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}

internal sealed record LocalizedFeedSnapshot(string? PlaceName, LocalWeather? Weather, LocalTraffic? Traffic);
internal sealed record LocalWeather(string Source, DateTimeOffset FetchedAt, DateTimeOffset ValidAt, DateTimeOffset ExpiresAt,
    double TemperatureC, string? Condition, double? PrecipitationMm, double? WindKph, LocalWeatherDay[] Forecast,
    LocalWeatherHour[] HourlyForecast);
internal sealed record LocalWeatherHour(DateTimeOffset ValidAt, double TemperatureC, string? Condition);
internal sealed record LocalWeatherDay(DateOnly Date, double LowC, double HighC, string? Condition);
internal sealed record LocalTraffic(string Source, DateTimeOffset FetchedAt, DateTimeOffset ExpiresAt,
    LocalTrafficIncident[] Incidents);
internal sealed record LocalTrafficIncident(string Description, string? Road, int? DelayMinutes, string? Category,
    double? KilometerMarker = null);
