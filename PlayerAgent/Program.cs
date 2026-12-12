using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;

if (args is ["--apply-portable-update", var updatePlan])
{
    return await PortableUpdate.Apply(updatePlan);
}

if (args.Contains("--version", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine(typeof(PlaybackCache).Assembly.GetName().Version?.ToString(3));
    return 0;
}

if (args.Contains("--help", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine("Usage: CastMeNow.PlayerAgent --controller <http(s)://host:port> [--data-dir <path>] [--port 5081] [--browser <path>] [--no-browser]");
    Console.WriteLine("Windows installed mode: CastMeNow.PlayerAgent --installed [--no-browser]");
    Console.WriteLine("Linux scheduled updates: --linux-update-times <HH:mm[,HH:mm]> [--linux-update-time-zone <IANA zone>]");
    return 0;
}

var installed = args.Contains("--installed", StringComparer.Ordinal);
var portable = installed ? null : PortableUpdate.Capture(args);
var readyToken = PortableUpdate.TakeReadyToken();
if (installed && !OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("Installed mode requires Windows.");
    return 1;
}

var builder = WebApplication.CreateBuilder(args.Where(arg => arg is not ("--installed" or "--no-browser")).ToArray());
var dataDirectory = Path.GetFullPath(builder.Configuration["data-dir"]
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CastMeNow", "PlayerAgent"));
var controllerAddress = builder.Configuration["controller"];
var controller = controllerAddress is null && installed && OperatingSystem.IsWindows()
    ? ReadInstalledController(dataDirectory)
    : ParseController(controllerAddress);
if (controller is null)
{
    Console.Error.WriteLine("Set --controller to the Cast Me Now origin, for example http://192.168.2.3:5080.");
    return 1;
}

LinuxUpdateSchedule? linuxUpdateSchedule = null;
var linuxUpdateTimes = builder.Configuration["linux-update-times"];
var linuxUpdateZone = builder.Configuration["linux-update-time-zone"];
if (linuxUpdateTimes is not null || linuxUpdateZone is not null)
{
    if (!OperatingSystem.IsLinux() || !LinuxUpdates.SupportsCurrentUser())
    {
        Console.Error.WriteLine("Scheduled Linux updates require an unprivileged Linux x64 player.");
        return 1;
    }

    try
    {
        linuxUpdateSchedule = LinuxUpdateSchedule.Parse(linuxUpdateTimes, linuxUpdateZone);
    }
    catch (ArgumentException error)
    {
        Console.Error.WriteLine(error.Message);
        return 1;
    }
}

var port = builder.Configuration.GetValue("port", 5081);
if (port is < 1 or > 65535)
{
    Console.Error.WriteLine("--port must be between 1 and 65535.");
    return 1;
}

Directory.CreateDirectory(dataDirectory);
FileStream cacheLock;
try
{
    cacheLock = File.Open(Path.Combine(dataDirectory, "agent.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
}
catch (IOException error) when ((installed || portable is not null) && (error.HResult & 0xffff) == 32) // ERROR_SHARING_VIOLATION
{
    return 0;
}
using var heldCacheLock = cacheLock;
var cache = new PlaybackCache(dataDirectory, controller);
var playerAddress = $"http://127.0.0.1:{port}";
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
builder.Services.AddSingleton(cache);
builder.Services.AddSingleton<ControllerSync>();
builder.Services.AddHostedService(services => services.GetRequiredService<ControllerSync>());
if (OperatingSystem.IsLinux() && linuxUpdateSchedule is { } schedule)
{
    builder.Services.AddSingleton(schedule);
    builder.Services.AddHostedService<LinuxUpdates>();
}
if ((installed || portable is not null) && OperatingSystem.IsWindows() && SignedUpdates.HasTrustRoot)
{
    builder.Services.AddHostedService(services =>
        new SignedUpdates(controller, dataDirectory, services.GetRequiredService<ILogger<SignedUpdates>>(),
            services.GetRequiredService<IHostApplicationLifetime>(), portable));
}

var app = builder.Build();
app.Use(async (context, next) =>
{
    if (context.Request.Host.Host is not ("127.0.0.1" or "localhost"))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.CacheControl = "no-store";
    await next(context);
});

app.MapGet("/", () => Results.Redirect("/player/"));
app.MapGet("/player/", () => PlayerResource("index.html", "text/html; charset=utf-8"));
app.MapGet("/player/player.css", () => PlayerResource("player.css", "text/css; charset=utf-8"));
app.MapGet("/player/announcement-templates.css", () => PlayerResource("announcement-templates.css", "text/css; charset=utf-8"));
app.MapGet("/player/birthday-slide.css", () => PlayerResource("birthday-slide.css", "text/css; charset=utf-8"));
app.MapGet("/player/birthday-slide.js", () => PlayerResource("birthday-slide.js", "text/javascript; charset=utf-8"));
app.MapGet("/player/extra-slides.css", () => PlayerResource("extra-slides.css", "text/css; charset=utf-8"));
app.MapGet("/player/extra-slides.js", () => PlayerResource("extra-slides.js", "text/javascript; charset=utf-8"));
app.MapGet("/player/weather-traffic-slide.css", () => PlayerResource("weather-traffic-slide.css", "text/css; charset=utf-8"));
app.MapGet("/player/weather-traffic-slide.js", () => PlayerResource("weather-traffic-slide.js", "text/javascript; charset=utf-8"));
app.MapGet("/player/calendar-slide.css", () => PlayerResource("calendar-slide.css", "text/css; charset=utf-8"));
app.MapGet("/player/calendar-slide.js", () => PlayerResource("calendar-slide.js", "text/javascript; charset=utf-8"));
app.MapGet("/assets/brand/{name}", (string name) => name switch
{
    "cast-dark.png" => PlayerResource($"assets/brand/{name}", "image/png"),
    "dm-sans-variable.ttf" or "instrument-sans-variable.ttf" => PlayerResource($"assets/brand/{name}", "font/ttf"),
    "OFL-DM-Sans.txt" or "OFL-Instrument-Sans.txt" => PlayerResource($"assets/brand/{name}", "text/plain; charset=utf-8"),
    _ => Results.NotFound()
});
app.MapGet("/player/backgrounds/{name}", (string name) => name is "erasmus-traffic.jpg" or "dutch-polders.jpg"
    ? PlayerResource($"backgrounds/{name}", "image/jpeg") : Results.NotFound());
app.MapGet("/player/brands/{name}", (string name) => name switch
{
    "eltra.svg" or "eltra-circuits.svg" or "vanwees.svg" => PlayerResource($"brands/{name}", "image/svg+xml"),
    "eltra-hero.jpg" or "vanwees-hero.jpg" => PlayerResource($"brands/{name}", "image/jpeg"),
    "eltra-motion.mp4" => PlayerResource($"brands/{name}", "video/mp4", enableRangeProcessing: true),
    _ => Results.NotFound()
});
app.MapGet("/player/player.js", () => PlayerResource("player.js", "text/javascript; charset=utf-8"));
app.MapGet("/api/player/loop", () => cache.LocalPlaylist() is { } loop
    ? Results.Ok(loop)
    : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
app.MapGet("/api/player/local-info", (ControllerSync sync, HttpResponse response, CancellationToken cancellationToken)
    => sync.LocalInfo(response, cancellationToken));
app.MapGet("/api/player/calendars/{id}", (string id, ControllerSync sync, HttpResponse response, CancellationToken cancellationToken)
    => sync.CalendarInfo(id, response, cancellationToken));
app.MapGet("/api/player/media/{id:guid}/{name}", (Guid id, string name, HttpResponse response) =>
{
    if (cache.FindMedia(id, name) is not { } asset) return Results.NotFound();
    if (asset.ContentType == "text/html")
    {
        response.Headers.ContentSecurityPolicy = "sandbox allow-scripts allow-forms";
        return Results.File(asset.Path, "text/html; charset=utf-8");
    }
    return Results.File(asset.Path, asset.ContentType, enableRangeProcessing: true);
});
app.MapPost("/api/player/check-in", (DisplayCheckIn checkIn, ControllerSync sync) =>
{
    sync.Observe(checkIn);
    return Results.NoContent();
});

await app.StartAsync();
if (OperatingSystem.IsLinux() && linuxUpdateSchedule is not null && !LinuxUpdates.TryPromoteRunningTrial(app.Logger))
{
    await app.StopAsync();
    return 1;
}
Console.WriteLine($"Player: {playerAddress}/player/");
if (!args.Contains("--no-browser") && !builder.Configuration.GetValue("no-browser", false))
{
    KioskBrowser.Start($"{playerAddress}/player/", dataDirectory, builder.Configuration["browser"]);
}
if (readyToken is { } token)
{
    PortableUpdate.SignalReady(dataDirectory, token);
}
await app.WaitForShutdownAsync();
return 0;

static IResult PlayerResource(string name, string contentType, bool enableRangeProcessing = false) => Results.Stream(
    typeof(PlaybackCache).Assembly.GetManifestResourceStream($"Player/{name}")!, contentType, enableRangeProcessing: enableRangeProcessing);

static Uri? ParseController(string? address) =>
    Uri.TryCreate(address, UriKind.Absolute, out var controller)
    && controller.Scheme is ("http" or "https") && controller.AbsolutePath == "/"
    && controller.UserInfo.Length == 0 && controller.Query.Length == 0 && controller.Fragment.Length == 0
    ? controller
    : null;

[SupportedOSPlatform("windows")]
static Uri? ReadInstalledController(string dataDirectory)
{
#if INSTALLER_TEST
    using var settings = Registry.CurrentUser.OpenSubKey(@"Software\CastMeNowInstallerTest\PlayerAgent");
#else
    using var settings = Registry.CurrentUser.OpenSubKey(@"Software\CastMeNow\PlayerAgent");
#endif
    if (ParseController(settings?.GetValue("ControllerUrl") as string) is { } configured)
    {
        return configured;
    }

    try
    {
        using var file = File.Open(Path.Combine(dataDirectory, "active.json"), FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var snapshot = JsonDocument.Parse(file);
        if (snapshot.RootElement.ValueKind == JsonValueKind.Object
            && snapshot.RootElement.TryGetProperty("controller", out var value) && value.ValueKind == JsonValueKind.String
            && ParseController(value.GetString()) is { } cached)
        {
            return cached;
        }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
    {
        // The package default is useful on a fresh install and when an old cache cannot be read.
    }

    return ParseController(settings?.GetValue("DefaultControllerUrl") as string);
}
