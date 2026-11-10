using System.Globalization;
using System.Security.Cryptography;

internal sealed class MyTvPairing(DeviceRegistry devices)
{
    public const string ApiPath = "/api/player/mytv";
    private const string PendingCookie = "CastMeNow.TV.Pending";
    private const string CredentialCookie = "CastMeNow.TV";
    private const int MaxPending = 64;
    private const int MaxPendingPerAddress = 4;
    private const int MaxApprovalAttempts = 10;
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AttemptWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CredentialLifetime = TimeSpan.FromDays(365);

    private readonly object gate = new();
    private readonly Dictionary<string, PendingTv> pending = new();
    private readonly Queue<DateTimeOffset> approvalAttempts = new();

    public RegisteredDevice? FindDevice(HttpRequest request)
    {
        var credential = request.Cookies[CredentialCookie];
        return credential?.Length == 64 && credential.All(char.IsAsciiHexDigit)
            ? devices.Find(DeviceId(credential), isTv: true)
            : null;
    }

    public bool RemovePlayer(string deviceId)
    {
        lock (gate)
        {
            if (!devices.Remove(deviceId)) return false;

            var approvals = pending.Where(entry => entry.Value.Credential is { } credential && DeviceId(credential) == deviceId)
                .Select(entry => entry.Key).ToArray();
            foreach (var token in approvals) pending.Remove(token);
            return true;
        }
    }

    public IResult Session(HttpContext context, string? ipAddress)
    {
        if (context.Request.Headers["X-CastMeNow-TV"] != "1")
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (FindDevice(context.Request) is not null)
        {
            SetCookie(context, CredentialCookie, context.Request.Cookies[CredentialCookie]!, CredentialLifetime);
            return Results.NoContent();
        }

        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            RemoveExpired(now);
            var token = context.Request.Cookies[PendingCookie];
            if (token is null || !pending.TryGetValue(token, out var entry))
            {
                if (pending.Count >= MaxPending
                    || pending.Values.Count(tv => tv.IpAddress == ipAddress && tv.Credential is null) >= MaxPendingPerAddress)
                {
                    return Retry(context, "Too many TVs are waiting to pair. Try again in a few minutes.", 10);
                }

                string code;
                do
                {
                    code = RandomNumberGenerator.GetInt32(10_000).ToString("D4", CultureInfo.InvariantCulture);
                } while (pending.Values.Any(tv => tv.Code == code));

                token = RandomNumberGenerator.GetHexString(64);
                entry = new PendingTv(code, ipAddress, now + CodeLifetime, now);
                pending.Add(token, entry);
                SetCookie(context, PendingCookie, token, CodeLifetime);
                return Results.Ok(new { entry.Code });
            }

            if (now - entry.LastPolledAt < PollInterval)
            {
                return Retry(context, "Wait before checking again.", 3);
            }

            pending[token] = entry with { LastPolledAt = now };
            if (entry.Credential is null) return Results.Ok(new { entry.Code });

            // Keep the approval until expiry so a TV can retry if the response was lost.
            devices.RegisterTv(DeviceId(entry.Credential), ipAddress);
            SetCookie(context, CredentialCookie, entry.Credential, CredentialLifetime);
            return Results.NoContent();
        }
    }

    public IResult Approve(HttpContext context, string? code)
    {
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            while (approvalAttempts.TryPeek(out var attempt) && now - attempt >= AttemptWindow)
            {
                approvalAttempts.Dequeue();
            }

            if (approvalAttempts.Count >= MaxApprovalAttempts)
            {
                return Retry(context, "Too many pairing attempts. Try again in a minute.", 60);
            }

            approvalAttempts.Enqueue(now);
            if (code?.Length != 4 || !code.All(char.IsAsciiDigit))
            {
                return Results.BadRequest(new { error = "Enter the four-digit code shown on the TV." });
            }

            RemoveExpired(now);
            foreach (var (token, entry) in pending)
            {
                if (entry.Code != code || entry.Credential is not null) continue;

                pending[token] = entry with { Credential = RandomNumberGenerator.GetHexString(64) };
                return Results.NoContent();
            }

            return Results.NotFound(new { error = "That code has expired, was already used, or is incorrect. Check the TV." });
        }
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var token in pending.Where(entry => entry.Value.ExpiresAt <= now).Select(entry => entry.Key).ToArray())
        {
            pending.Remove(token);
        }
    }

    private static string DeviceId(string credential) =>
        "tv-" + Convert.ToHexString(SHA256.HashData(Convert.FromHexString(credential))).ToLowerInvariant();

    private static void SetCookie(HttpContext context, string name, string value, TimeSpan lifetime) =>
        context.Response.Cookies.Append(name, value, new CookieOptions
        {
            Path = ApiPath,
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            MaxAge = lifetime
        });

    private static IResult Retry(HttpContext context, string error, int seconds)
    {
        context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return Results.Json(new { error }, statusCode: StatusCodes.Status429TooManyRequests);
    }

    private sealed record PendingTv(string Code, string? IpAddress, DateTimeOffset ExpiresAt,
        DateTimeOffset LastPolledAt, string? Credential = null);
}

internal sealed record TvPairApproval(string? Code);
