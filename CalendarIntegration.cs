using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

/// <summary>Controller-only read-only calendar access. Credentials never enter a slide or player response.</summary>
internal sealed partial class CalendarIntegration : IDisposable
{
    private const string MicrosoftScope = "https://graph.microsoft.com/Calendars.Read.Shared offline_access";
    private const string GoogleScope = "https://www.googleapis.com/auth/calendar.events.readonly";
    private readonly object gate = new();
    private readonly string statePath;
    private readonly IDataProtector protector;
    private readonly HttpClient http;
    private readonly bool ownsHttp;
    private readonly bool credentialStorageAvailable;
    private readonly TimeProvider clock;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> providerLocks = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> sourceLocks = new();
    private readonly ConcurrentDictionary<string, CalendarAgenda> cache = new();
    private readonly ConcurrentDictionary<string, CalendarAuthAttempt> attempts = new();
    private CalendarIntegrationState state = new([], []);
    private bool unreadableStore;

    public CalendarIntegration(string dataDirectory) : this(dataDirectory, null, null, null) { }

    internal CalendarIntegration(string dataDirectory, HttpClient? client, IDataProtector? testProtector, TimeProvider? timeProvider)
    {
        Directory.CreateDirectory(dataDirectory);
        statePath = Path.Combine(dataDirectory, "calendar-integrations.protected");
        clock = timeProvider ?? TimeProvider.System;
        credentialStorageAvailable = testProtector is not null || OperatingSystem.IsWindows();
        if (testProtector is not null) protector = testProtector;
        else if (OperatingSystem.IsWindows())
        {
            var keys = new DirectoryInfo(Path.Combine(dataDirectory, ".calendar-keys"));
            protector = DataProtectionProvider.Create(keys, options =>
            {
                options.SetApplicationName("CastMeNow.CalendarIntegration");
                if (OperatingSystem.IsWindows()) options.ProtectKeysWithDpapi();
            })
                .CreateProtector("CalendarConnections.v1");
        }
        else protector = new EphemeralDataProtectionProvider().CreateProtector("CalendarConnections.v1");
        ownsHttp = client is null;
        http = client ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        if (File.Exists(statePath))
        {
            try
            {
                state = JsonSerializer.Deserialize<CalendarIntegrationState>(protector.Unprotect(File.ReadAllText(statePath)), JsonStateFile.Options)
                    ?? throw new JsonException();
            }
            catch (Exception exception) when (exception is CryptographicException or JsonException or IOException)
            {
                // Do not overwrite credentials that belong to a different Windows account/key ring.
                unreadableStore = true;
            }
        }
    }

    public object Overview()
    {
        lock (gate)
        {
            return new
            {
                StorageAvailable = credentialStorageAvailable && !unreadableStore,
                StorageMessage = unreadableStore ? "The saved calendar connections cannot be opened by this Windows account. Restore the original account and key folder before changing connections."
                    : !credentialStorageAvailable ? "Saving calendar connections requires the Windows controller with encrypted credential storage." : null,
                Connections = new[] { "microsoft", "google" }.Select(provider =>
                {
                    var item = state.Connections.FirstOrDefault(entry => entry.Provider == provider);
                    return new CalendarConnectionView(provider, ProviderName(provider), item is not null,
                        !string.IsNullOrEmpty(item?.RefreshToken), item?.ClientId ?? "", item?.TenantId ?? "organizations",
                        item?.RedirectUri ?? "", !string.IsNullOrEmpty(item?.ClientSecret), Scope(provider));
                }).ToArray(),
                Sources = state.Sources
            };
        }
    }

    public void SaveConnection(string provider, CalendarConnectionEdit edit, HttpRequest request)
    {
        provider = Provider(provider);
        var clientId = RequiredText(edit.ClientId, "Enter the application client ID.", 512);
        var tenant = provider == "microsoft" ? (edit.TenantId?.Trim() is { Length: > 0 } value ? value : "organizations") : "";
        if (provider == "microsoft" && !Regex.IsMatch(tenant, @"\A[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}\z"))
            throw new ArgumentException("Enter a Microsoft tenant ID or verified domain.");
        var redirect = ValidateRedirect(provider, edit.RedirectUri, request);
        lock (gate)
        {
            EnsureStorage();
            var old = state.Connections.FirstOrDefault(entry => entry.Provider == provider);
            var secret = string.IsNullOrWhiteSpace(edit.ClientSecret) ? old?.ClientSecret : edit.ClientSecret.Trim();
            if (string.IsNullOrEmpty(secret) || secret.Length > 4096 || secret.Any(char.IsControl))
                throw new ArgumentException("Enter the application's client secret. An empty field keeps a saved secret.");
            // Re-saving unchanged settings must not disconnect an already authorized account.
            if (old is not null && old.ClientId == clientId && old.ClientSecret == secret && old.TenantId == tenant && old.RedirectUri == redirect) return;
            var updated = new CalendarConnectionState(provider, clientId, secret, tenant, redirect, null, null, null, (old?.Revision ?? 0) + 1);
            Save(state with { Connections = state.Connections.Where(entry => entry.Provider != provider).Append(updated).ToArray() });
        }
        ClearProvider(provider);
    }

    public CalendarAuthorization BeginAuthorization(string provider, HttpContext context)
    {
        provider = Provider(provider);
        CalendarConnectionState connection;
        lock (gate)
        {
            EnsureStorage();
            connection = FindConnection(provider) ?? throw new ArgumentException("Save the application's client ID, secret and callback address first.");
        }
        foreach (var old in attempts.Where(entry => entry.Value.ExpiresAt <= clock.GetUtcNow()).Select(entry => entry.Key)) attempts.TryRemove(old, out _);
        if (attempts.Count >= 100) throw new ArgumentException("Too many sign-in requests. Wait a few minutes before trying again.");
        var stateValue = RandomValue();
        var verifier = RandomValue();
        var correlation = RandomValue();
        var expiry = clock.GetUtcNow().AddMinutes(10);
        attempts[stateValue] = new(provider, verifier, correlation, expiry, connection.Revision);
        context.Response.Cookies.Append(CookieName(provider), correlation, new CookieOptions
        {
            HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax,
            Path = CallbackPath(provider), MaxAge = TimeSpan.FromMinutes(10), IsEssential = true
        });
        var parameters = new Dictionary<string, string>
        {
            ["client_id"] = connection.ClientId, ["redirect_uri"] = connection.RedirectUri,
            ["response_type"] = "code", ["scope"] = Scope(provider), ["state"] = stateValue,
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), ["code_challenge_method"] = "S256"
        };
        if (provider == "google") { parameters["access_type"] = "offline"; parameters["prompt"] = "consent"; }
        else { parameters["response_mode"] = "query"; parameters["prompt"] = "select_account"; }
        return new CalendarAuthorization(AuthorizeEndpoint(connection) + "?" + Query(parameters), expiry);
    }

    public async Task<bool> CompleteAuthorizationAsync(string provider, HttpContext context, CancellationToken cancellationToken)
    {
        provider = Provider(provider);
        var stateValue = context.Request.Query["state"].ToString();
        if (stateValue.Length > 256 || !attempts.TryRemove(stateValue, out var attempt) || attempt.Provider != provider
            || attempt.ExpiresAt <= clock.GetUtcNow()) return false;
        var cookie = context.Request.Cookies[CookieName(provider)];
        context.Response.Cookies.Delete(CookieName(provider), new CookieOptions { Path = CallbackPath(provider), Secure = context.Request.IsHttps });
        if (cookie is null || !FixedEquals(cookie, attempt.Correlation) || context.Request.Query.ContainsKey("error")) return false;
        var code = context.Request.Query["code"].ToString();
        if (code.Length is < 1 or > 16384) return false;
        var semaphore = providerLocks.GetOrAdd(provider, _ => new(1, 1));
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            CalendarConnectionState? connection;
            lock (gate) connection = FindConnection(provider);
            if (connection is null || connection.Revision != attempt.Revision) return false;
            var form = TokenForm(connection);
            form["grant_type"] = "authorization_code";
            form["code"] = code;
            form["code_verifier"] = attempt.Verifier;
            form["redirect_uri"] = connection.RedirectUri;
            var token = await FetchTokenAsync(connection, form, cancellationToken);
            if (string.IsNullOrEmpty(token.RefreshToken)) return false;
            lock (gate)
            {
                if (FindConnection(provider)?.Revision != connection.Revision) return false;
                Save(ReplaceConnection(connection with { AccessToken = token.AccessToken, RefreshToken = token.RefreshToken, AccessExpiresAt = token.ExpiresAt }));
            }
            ClearCache(provider);
            return true;
        }
        catch (Exception exception) when (exception is CalendarProviderException or HttpRequestException or JsonException or TaskCanceledException
            or IOException or CryptographicException or ArgumentException)
        {
            return false;
        }
        finally { semaphore.Release(); }
    }

    public void Disconnect(string provider)
    {
        provider = Provider(provider);
        lock (gate)
        {
            EnsureStorage();
            var connection = FindConnection(provider);
            if (connection is not null) Save(ReplaceConnection(connection with
            {
                AccessToken = null, RefreshToken = null, AccessExpiresAt = null, Revision = connection.Revision + 1
            }));
        }
        ClearProvider(provider);
    }

    public CalendarSource SaveSource(string? id, CalendarSourceEdit edit)
    {
        var provider = Provider(edit.Provider);
        var name = RequiredText(edit.Name, "Enter the room or calendar display name.", 100);
        var calendarId = RequiredText(edit.CalendarId, "Enter the room mailbox or calendar ID.", 512);
        if (provider == "microsoft" && calendarId != "me"
            && (!System.Net.Mail.MailAddress.TryCreate(calendarId, out var address) || address.Address != calendarId))
            throw new ArgumentException("Enter the Microsoft room mailbox email address, or me for your own calendar.");
        var zone = NormalizeTimeZone(edit.TimeZone);
        lock (gate)
        {
            EnsureStorage();
            if (id is not null && !state.Sources.Any(entry => entry.Id == NormalizeId(id)))
                throw new ArgumentException("Calendar source not found.");
            var source = new CalendarSource(id is null ? Guid.NewGuid().ToString("N") : NormalizeId(id), name, provider, calendarId, zone, edit.ShowTitles);
            Save(state with { Sources = state.Sources.Where(entry => entry.Id != source.Id).Append(source).ToArray() });
            cache.TryRemove(source.Id, out _);
            return source;
        }
    }

    public bool DeleteSource(string id)
    {
        id = NormalizeId(id);
        lock (gate)
        {
            EnsureStorage();
            if (!state.Sources.Any(entry => entry.Id == id)) return false;
            Save(state with { Sources = state.Sources.Where(entry => entry.Id != id).ToArray() });
        }
        cache.TryRemove(id, out _);
        return true;
    }

    public bool HasSource(string id)
    {
        if (!Guid.TryParse(id, out var parsed)) return false;
        lock (gate) return state.Sources.Any(entry => entry.Id == parsed.ToString("N"));
    }

    public async Task<CalendarAgenda> GetAgendaAsync(string sourceId, CancellationToken cancellationToken)
    {
        sourceId = NormalizeId(sourceId);
        CalendarSource? source;
        lock (gate) source = state.Sources.FirstOrDefault(entry => entry.Id == sourceId);
        if (source is null) return Empty(sourceId, "", "", "UTC", "setup", "Choose a configured calendar source in the controller.");
        var semaphore = sourceLocks.GetOrAdd(sourceId, _ => new(1, 1));
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            if (cache.TryGetValue(sourceId, out var cached) && cached.FetchedAt.AddSeconds(cached.Status == "ready" ? 45 : 15) > now
                && cached.ExpiresAt > now)
            {
                lock (gate)
                {
                    if (!state.Sources.Contains(source)) return Empty(source, "setup", "Choose a configured calendar source in the controller.");
                    if (string.IsNullOrEmpty(FindConnection(source.Provider)?.RefreshToken))
                        return Empty(source, "disconnected", "Connect the calendar account in controller Settings.");
                }
                return cached with { ServerNow = now };
            }
            CalendarConnectionState? connection;
            lock (gate) connection = FindConnection(source.Provider);
            if (connection is null) return Empty(source, "setup", "Configure this calendar provider in controller Settings.");
            if (string.IsNullOrEmpty(connection.RefreshToken)) return Empty(source, "disconnected", "Connect the calendar account in controller Settings.");
            try
            {
                var token = await AccessTokenAsync(source.Provider, false, cancellationToken);
                IReadOnlyList<CalendarAgendaEvent> events;
                try { events = await LoadEventsAsync(source, token, now, cancellationToken); }
                catch (CalendarProviderException exception) when (exception.Unauthorized)
                {
                    token = await AccessTokenAsync(source.Provider, true, cancellationToken);
                    events = await LoadEventsAsync(source, token, now, cancellationToken);
                }
                // Deleting/updating a source or disconnecting during the HTTP request cannot reveal old events.
                lock (gate)
                {
                    if (!state.Sources.Contains(source) || FindConnection(source.Provider)?.Revision != connection.Revision)
                        return Empty(source, "disconnected", "The calendar connection changed. Refresh the display.");
                }
                var ordered = events.Where(entry => entry.End > now && entry.Start < now.AddDays(2)).OrderBy(entry => entry.Start).ThenBy(entry => entry.End).ToArray();
                var busy = ordered.Where(entry => entry.Busy && entry.Start <= now && entry.End > now).ToArray();
                var availableUntil = busy.Length > 0 ? BusyUntil(ordered, now) : ordered.FirstOrDefault(entry => entry.Busy)?.Start;
                var agenda = new CalendarAgenda(source.Id, source.Name, source.Provider, source.TimeZone, "ready", null,
                    now, now, now.AddMinutes(2), busy.Length > 0 ? "busy" : "available", availableUntil, ordered);
                cache[sourceId] = agenda;
                return agenda;
            }
            catch (Exception exception) when (exception is CalendarProviderException or HttpRequestException or JsonException or TaskCanceledException
                or FormatException or IOException or CryptographicException or ArgumentException)
            {
                var disconnected = exception is CalendarProviderException { Reconnect: true };
                var permission = exception is CalendarProviderException { Forbidden: true };
                var failure = Empty(source, disconnected ? "disconnected" : "error", disconnected
                    ? "Reconnect the calendar account in controller Settings."
                    : permission ? "The connected account cannot read this calendar. Check its sharing permissions and calendar ID."
                    : "Calendar information is temporarily unavailable. The player will retry.");
                cache[sourceId] = failure;
                return failure;
            }
        }
        finally { semaphore.Release(); }
    }

    private async Task<string> AccessTokenAsync(string provider, bool refresh, CancellationToken cancellationToken)
    {
        var semaphore = providerLocks.GetOrAdd(provider, _ => new(1, 1));
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            CalendarConnectionState connection;
            lock (gate) connection = FindConnection(provider) ?? throw new CalendarProviderException(reconnect: true);
            if (!refresh && connection.AccessExpiresAt > clock.GetUtcNow().AddMinutes(1) && !string.IsNullOrEmpty(connection.AccessToken)) return connection.AccessToken;
            if (string.IsNullOrEmpty(connection.RefreshToken)) throw new CalendarProviderException(reconnect: true);
            var form = TokenForm(connection);
            form["grant_type"] = "refresh_token";
            form["refresh_token"] = connection.RefreshToken;
            CalendarToken token;
            try { token = await FetchTokenAsync(connection, form, cancellationToken); }
            catch (CalendarProviderException exception) when (exception.Reconnect)
            {
                var invalidated = false;
                lock (gate)
                {
                    if (FindConnection(provider)?.Revision == connection.Revision)
                    {
                        Save(ReplaceConnection(connection with { AccessToken = null, RefreshToken = null, AccessExpiresAt = null, Revision = connection.Revision + 1 }));
                        invalidated = true;
                    }
                }
                if (invalidated) ClearProvider(provider);
                throw;
            }
            lock (gate)
            {
                if (FindConnection(provider)?.Revision != connection.Revision) throw new CalendarProviderException(reconnect: true);
                Save(ReplaceConnection(connection with { AccessToken = token.AccessToken,
                    RefreshToken = token.RefreshToken ?? connection.RefreshToken, AccessExpiresAt = token.ExpiresAt }));
            }
            return token.AccessToken;
        }
        finally { semaphore.Release(); }
    }

    private async Task<CalendarToken> FetchTokenAsync(CalendarConnectionState connection, Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint(connection)) { Content = new FormUrlEncodedContent(form) };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        using var data = await ReadJsonAsync(response, 128 * 1024, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = Text(data.RootElement, "error");
            throw new CalendarProviderException(reconnect: error is "invalid_grant" or "invalid_client" or "interaction_required" or "consent_required");
        }
        var root = data.RootElement;
        var token = Text(root, "access_token");
        var refresh = Text(root, "refresh_token");
        if (string.IsNullOrEmpty(token) || token.Length > 65536 || token.Any(char.IsControl)
            || (refresh is not null && (refresh.Length > 65536 || refresh.Any(char.IsControl)))
            || (Text(root, "token_type") is { } type && !type.Equals("Bearer", StringComparison.OrdinalIgnoreCase))) throw new CalendarProviderException();
        if (Text(root, "scope") is { } granted && !granted.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(scope =>
            scope.Equals(connection.Provider == "microsoft" ? "Calendars.Read.Shared" : GoogleScope, StringComparison.OrdinalIgnoreCase)
            || connection.Provider == "microsoft" && scope.Equals("https://graph.microsoft.com/Calendars.Read.Shared", StringComparison.OrdinalIgnoreCase)))
            throw new CalendarProviderException(reconnect: true);
        if (!root.TryGetProperty("expires_in", out var expires) || expires.ValueKind != JsonValueKind.Number
            || !expires.TryGetInt32(out var suppliedSeconds) || suppliedSeconds <= 0)
            throw new CalendarProviderException();
        var seconds = Math.Min(suppliedSeconds, 86400);
        return new(token, string.IsNullOrEmpty(refresh) ? null : refresh, clock.GetUtcNow().AddSeconds(seconds));
    }

    private CalendarConnectionState? FindConnection(string provider) => state.Connections.FirstOrDefault(entry => entry.Provider == provider);
    private CalendarIntegrationState ReplaceConnection(CalendarConnectionState connection) => state with
    { Connections = state.Connections.Where(entry => entry.Provider != connection.Provider).Append(connection).ToArray() };

    private void Save(CalendarIntegrationState updated)
    {
        EnsureStorage();
        var encrypted = protector.Protect(JsonSerializer.Serialize(updated, JsonStateFile.Options));
        var temporary = statePath + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream)) { writer.Write(encrypted); writer.Flush(); stream.Flush(true); }
            File.Move(temporary, statePath, true);
            state = updated;
        }
        finally { File.Delete(temporary); }
    }

    private void EnsureStorage()
    {
        if (!credentialStorageAvailable) throw new ArgumentException("Saving calendar connections requires the Windows controller with encrypted credential storage.");
        if (unreadableStore) throw new ArgumentException("The saved calendar connections cannot be opened. Restore the original Windows account and key folder before making changes.");
    }

    private void ClearProvider(string provider)
    {
        foreach (var entry in attempts.Where(entry => entry.Value.Provider == provider).Select(entry => entry.Key)) attempts.TryRemove(entry, out _);
        ClearCache(provider);
    }

    private void ClearCache(string provider)
    {
        string[] ids;
        lock (gate) ids = state.Sources.Where(entry => entry.Provider == provider).Select(entry => entry.Id).ToArray();
        foreach (var id in ids) cache.TryRemove(id, out _);
    }

    private CalendarAgenda Empty(CalendarSource source, string status, string message) => Empty(source.Id, source.Name, source.Provider, source.TimeZone, status, message);
    private CalendarAgenda Empty(string id, string room, string provider, string zone, string status, string message)
    {
        var now = clock.GetUtcNow();
        return new(id, room, provider, zone, status, message, now, now, now.AddSeconds(15), "unknown", null, []);
    }

    private static DateTimeOffset? BusyUntil(IEnumerable<CalendarAgendaEvent> events, DateTimeOffset now)
    {
        var end = now;
        foreach (var entry in events.Where(entry => entry.Busy).OrderBy(entry => entry.Start))
        {
            if (entry.Start > end) break;
            if (entry.End > end) end = entry.End;
        }
        return end > now ? end : null;
    }

    private static string ValidateRedirect(string provider, string? value, HttpRequest request)
    {
        var candidate = value?.Trim();
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || uri.AbsolutePath != CallbackPath(provider) || uri.Scheme is not ("http" or "https")
            || uri.Scheme == "http" && !uri.IsLoopback)
            throw new ArgumentException("Use the exact calendar callback address on this controller. HTTP callbacks must use localhost or a loopback address.");
        // A callback must return to the local operator's current controller origin, never an arbitrary recipient.
        if (!uri.Host.Equals(request.Host.Host, StringComparison.OrdinalIgnoreCase) || uri.Port != (request.Host.Port ?? (request.IsHttps ? 443 : 80))
            || !uri.Scheme.Equals(request.Scheme, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The callback address must use the current controller address, scheme and port.");
        return uri.AbsoluteUri;
    }

    public static string CallbackPath(string provider) => "/api/controller/calendars/oauth/" + Provider(provider) + "/callback";
    private static string CookieName(string provider) => "CastMeNow.CalendarAuth." + provider;
    private static string RandomValue() => Base64Url(RandomNumberGenerator.GetBytes(32));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static bool FixedEquals(string a, string b) => a.Length == b.Length && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    private static string Scope(string provider) => provider == "microsoft" ? MicrosoftScope : GoogleScope;
    private static string AuthorizeEndpoint(CalendarConnectionState connection) => connection.Provider == "microsoft"
        ? "https://login.microsoftonline.com/" + Uri.EscapeDataString(connection.TenantId) + "/oauth2/v2.0/authorize" : "https://accounts.google.com/o/oauth2/v2/auth";
    private static string TokenEndpoint(CalendarConnectionState connection) => connection.Provider == "microsoft"
        ? "https://login.microsoftonline.com/" + Uri.EscapeDataString(connection.TenantId) + "/oauth2/v2.0/token" : "https://oauth2.googleapis.com/token";
    private static Dictionary<string, string> TokenForm(CalendarConnectionState connection) => new()
    { ["client_id"] = connection.ClientId, ["client_secret"] = connection.ClientSecret };
    private static string Query(IEnumerable<KeyValuePair<string, string>> values) => string.Join("&", values.Select(entry => Uri.EscapeDataString(entry.Key) + "=" + Uri.EscapeDataString(entry.Value)));
    private static string Provider(string? value) => value is "microsoft" or "google" ? value : throw new ArgumentException("Choose Microsoft 365 or Google Calendar.");
    private static string ProviderName(string provider) => provider == "microsoft" ? "Microsoft 365" : "Google Calendar";
    private static string NormalizeId(string id) => Guid.TryParse(id, out var parsed) ? parsed.ToString("N") : throw new ArgumentException("Choose a calendar source.");
    private static string RequiredText(string? value, string error, int length)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) || text.Length > length || text.Any(char.IsControl) ? throw new ArgumentException(error) : text;
    }

    internal static string NormalizeTimeZone(string? value)
    {
        var zone = string.IsNullOrWhiteSpace(value) ? "Europe/Amsterdam" : value.Trim();
        if (zone.Length > 100) throw new ArgumentException("Choose a supported calendar timezone, such as Europe/Amsterdam.");
        try
        {
            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(zone, out var iana)) zone = iana;
            _ = TimeZoneInfo.FindSystemTimeZoneById(zone);
            return zone;
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        { throw new ArgumentException("Choose a supported calendar timezone, such as Europe/Amsterdam."); }
    }

    private static string? Text(JsonElement element, string property)
    {
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (element.ValueKind != JsonValueKind.Object) throw new CalendarProviderException();
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new CalendarProviderException();
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, int maximumBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > maximumBytes) throw new CalendarProviderException();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var bytes = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(bytes, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maximumBytes) throw new CalendarProviderException();
            buffer.Write(bytes, 0, read);
        }
        return JsonDocument.Parse(buffer.ToArray());
    }

    public void Dispose() { if (ownsHttp) http.Dispose(); }
}

internal sealed record CalendarConnectionEdit(string? ClientId, string? ClientSecret, string? TenantId, string? RedirectUri);
internal sealed record CalendarSourceEdit(string? Name, string? Provider, string? CalendarId, string? TimeZone, bool ShowTitles = false);
internal sealed record CalendarSource(string Id, string Name, string Provider, string CalendarId, string TimeZone, bool ShowTitles);
internal sealed record CalendarConnectionView(string Provider, string Name, bool Configured, bool Connected, string ClientId, string TenantId, string RedirectUri, bool HasClientSecret, string Scope);
internal sealed record CalendarAuthorization(string AuthorizationUrl, DateTimeOffset ExpiresAt);
internal sealed record CalendarAgenda(string SourceId, string RoomName, string Provider, string TimeZone, string Status, string? Message,
    DateTimeOffset ServerNow, DateTimeOffset FetchedAt, DateTimeOffset ExpiresAt, string Availability, DateTimeOffset? AvailableUntil, IReadOnlyList<CalendarAgendaEvent> Events);
internal sealed record CalendarAgendaEvent(string Title, DateTimeOffset Start, DateTimeOffset End, bool AllDay, bool Busy, bool IsPrivate);
internal sealed record CalendarIntegrationState(CalendarConnectionState[] Connections, CalendarSource[] Sources);
internal sealed record CalendarConnectionState(string Provider, string ClientId, string ClientSecret, string TenantId, string RedirectUri,
    string? AccessToken, string? RefreshToken, DateTimeOffset? AccessExpiresAt, int Revision);
internal sealed record CalendarAuthAttempt(string Provider, string Verifier, string Correlation, DateTimeOffset ExpiresAt, int Revision);
internal sealed record CalendarToken(string AccessToken, string? RefreshToken, DateTimeOffset ExpiresAt);
internal sealed class CalendarProviderException(bool unauthorized = false, bool forbidden = false, bool reconnect = false) : Exception("Calendar provider request failed.")
{
    public bool Unauthorized { get; } = unauthorized;
    public bool Forbidden { get; } = forbidden;
    public bool Reconnect { get; } = reconnect;
}
