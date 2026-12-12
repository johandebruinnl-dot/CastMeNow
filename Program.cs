using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting.WindowsServices;

const long maxMultipartRequestBytes = 110L * 1024 * 1024;
const string serviceName = "CastMeNow";
const string windowsAgentInstallerPath = "/api/controller/agent-downloads/windows-msi";
const string windowsAgentDownloadPath = "/api/controller/agent-downloads/windows-x64";
const string windowsAgentExePath = "/api/controller/agent-downloads/windows-exe";
const string linuxAgentDownloadPath = "/api/controller/agent-downloads/linux-x64";
const string linuxArmAgentDownloadPath = "/api/controller/agent-downloads/linux-arm64";
const string manualAgentVersion = "1.3.11";
const string linuxScheduledAgentVersion = "1.3.6";
const string manualWindowsAgent = "CastMeNow.PlayerAgent-win-x64-" + manualAgentVersion;

var isWindowsService = WindowsServiceHelpers.IsWindowsService();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = isWindowsService ? AppContext.BaseDirectory : null
});
if (isWindowsService)
{
    // The launcher reads this file to resume the service with the same data path and listener.
    builder.Configuration.AddJsonFile("appsettings.json", optional: true, reloadOnChange: false);
}
builder.Services.AddWindowsService(options => options.ServiceName = serviceName);
// OAuth callback query strings contain short-lived authorization codes. Do not write request URLs to logs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
{
    builder.WebHost.UseUrls("http://127.0.0.1:5080");
}

var dataDirectory = builder.Configuration["CASTMENOW_DATA_DIR"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data");
var pauseFile = Path.Combine(dataDirectory, "controller-paused");
if (isWindowsService && File.Exists(pauseFile))
{
    // Acknowledge the service start and stop cleanly without binding any HTTP endpoints.
    var pausedBuilder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        ContentRootPath = AppContext.BaseDirectory
    });
    pausedBuilder.Services.AddWindowsService(options => options.ServiceName = serviceName);
    var pausedHost = pausedBuilder.Build();
    var lifetime = pausedHost.Services.GetRequiredService<IHostApplicationLifetime>();
    using var stopOnStart = lifetime.ApplicationStarted.Register(lifetime.StopApplication);
    await pausedHost.RunAsync();
    return;
}

var canShutDown = isWindowsService && builder.Configuration.GetValue<bool>("CASTMENOW_MANAGED_SHUTDOWN");
var pauseGate = new object();
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = Video.MaxBytes;
    options.ValueLengthLimit = 8 * 1024 * 1024;
});
var app = builder.Build();
var mediaStorage = new MediaStorageSettings(dataDirectory, app.Environment.WebRootPath);
var store = new PlaylistStore(dataDirectory, mediaStorage.Open(app.Logger));
var devices = new DeviceRegistry(dataDirectory);
var playerTargetsGate = new object();
var controllerSettings = new ControllerSettings(dataDirectory);
var feedConfiguration = new ConfigurationBuilder()
    .SetBasePath(Path.GetFullPath(dataDirectory))
    .AddJsonFile("feed-settings.json", optional: true)
    .AddConfiguration(builder.Configuration)
    .Build();
var feeds = new LocalizedFeeds(feedConfiguration, dataDirectory);
using var calendars = new CalendarIntegration(dataDirectory);

app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    var isRead = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method);
    var isAgentDownload = isRead && (path.Value is windowsAgentInstallerPath or windowsAgentDownloadPath or windowsAgentExePath
        or linuxAgentDownloadPath or linuxArmAgentDownloadPath);
    var isBrandAsset = isRead && (path.Value == "/controller.css" || path.StartsWithSegments("/assets/brand"));
    var isPlayerPath = path.StartsWithSegments("/player")
        || path.StartsWithSegments("/api/player")
        || string.Equals(path.Value?.TrimEnd('/'), "/mytv", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path.Value, "/sample.svg", StringComparison.OrdinalIgnoreCase);

    if (!isPlayerPath && !isAgentDownload && !isBrandAsset && !IsLocalOperator(context, controllerSettings.Read().Address))
    {
        if (isRead && path.Value == "/")
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Redirect("/player/setup/");
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsync("Open the controller editor on the Windows host. The TV uses /player/.");
        return;
    }

    context.Response.Headers.XContentTypeOptions = "nosniff";
    if (path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-store";
    }

    await next(context);
});

app.UseDefaultFiles();
app.UseStaticFiles();

IResult EditorPage() => Results.File(Path.Combine(app.Environment.WebRootPath, "index.html"), "text/html; charset=utf-8");
app.MapGet("/players", EditorPage);
app.MapGet("/downloads", EditorPage);
app.MapGet("/settings", EditorPage);
app.MapGet("/api/controller", () => GetControllerView(store.GetControllerState()));
app.MapGet("/api/controller/calendars", () => Results.Ok(calendars.Overview()));
app.MapPut("/api/controller/calendars/connections/{provider}", (string provider, CalendarConnectionEdit edit, HttpContext context) =>
    HasEditorHeader(context.Request) ? CalendarAction(() =>
    {
        calendars.SaveConnection(provider, edit, context.Request);
        return Results.Ok(calendars.Overview());
    }) : Results.StatusCode(StatusCodes.Status403Forbidden));
app.MapPost("/api/controller/calendars/connections/{provider}/authorize", (string provider, HttpContext context) =>
    HasEditorHeader(context.Request) ? CalendarAction(() => Results.Ok(calendars.BeginAuthorization(provider, context)))
        : Results.StatusCode(StatusCodes.Status403Forbidden));
app.MapDelete("/api/controller/calendars/connections/{provider}", (string provider, HttpContext context) =>
    HasEditorHeader(context.Request) ? CalendarAction(() =>
    {
        calendars.Disconnect(provider);
        return Results.Ok(calendars.Overview());
    }) : Results.StatusCode(StatusCodes.Status403Forbidden));
app.MapGet("/api/controller/calendars/oauth/{provider}/callback", async (string provider, HttpContext context, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (provider is not ("microsoft" or "google")) return Results.NotFound();
    var connected = await calendars.CompleteAuthorizationAsync(provider, context, cancellationToken);
    return Results.Redirect(connected ? "/settings?calendar=connected" : "/settings?calendar=failed");
});
app.MapPost("/api/controller/calendars/sources", (CalendarSourceEdit edit, HttpContext context) =>
    HasEditorHeader(context.Request) ? CalendarAction(() => Results.Ok(calendars.SaveSource(null, edit)))
        : Results.StatusCode(StatusCodes.Status403Forbidden));
app.MapPut("/api/controller/calendars/sources/{id}", (string id, CalendarSourceEdit edit, HttpContext context) =>
    HasEditorHeader(context.Request) ? CalendarAction(() => calendars.HasSource(id)
        ? Results.Ok(calendars.SaveSource(id, edit)) : Results.NotFound(new { error = "Calendar source not found." }))
        : Results.StatusCode(StatusCodes.Status403Forbidden));
app.MapDelete("/api/controller/calendars/sources/{id}", (string id, HttpContext context) =>
    HasEditorHeader(context.Request) ? CalendarAction(() => calendars.HasSource(id) && calendars.DeleteSource(id)
        ? Results.NoContent() : Results.NotFound(new { error = "Calendar source not found." }))
        : Results.StatusCode(StatusCodes.Status403Forbidden));
app.MapGet("/api/controller/calendars/sources/{id}/agenda", async (string id, CancellationToken cancellationToken) =>
    calendars.HasSource(id) ? Results.Ok(await calendars.GetAgendaAsync(id, cancellationToken)) : Results.NotFound());
app.MapGet("/api/controller/media-storage", () => mediaStorage.Read());
app.MapPut("/api/controller/media-storage", (HttpContext context, MediaStorageEdit edit) =>
{
    if (!HasEditorHeader(context.Request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Handle(() =>
    {
        try
        {
            return Results.Ok(mediaStorage.Schedule(edit.Path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            app.Logger.LogWarning(exception, "Could not schedule the media storage change.");
            return Results.BadRequest(new { error = "Choose a local media folder the controller can write to." });
        }
    });
});
app.MapGet("/api/controller/backup", (HttpContext context) =>
{
    if (!HasEditorHeader(context.Request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    try
    {
        var archive = ControllerBackup.Create(dataDirectory, store, mediaStorage);
        return Results.File(archive, "application/zip", $"castmenow-config-{DateTime.UtcNow:yyyy-MM-dd}.zip");
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
        app.Logger.LogError(exception, "Could not create the controller configuration backup.");
        return Results.Json(new { error = "The controller could not create the configuration backup." }, statusCode: StatusCodes.Status500InternalServerError);
    }
});
app.MapGet("/api/controller/service", () => new { canShutDown = canShutDown && !File.Exists(pauseFile) });
app.MapPost("/api/controller/shutdown", (HttpContext context) =>
{
    if (!HasEditorHeader(context.Request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (!canShutDown)
    {
        return Results.Conflict(new { error = "This controller was started without the Cast Me Now launcher." });
    }

    try
    {
        lock (pauseGate)
        {
            if (!File.Exists(pauseFile)) JsonStateFile.Write(pauseFile, true);
        }
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
        app.Logger.LogError(exception, "Could not save the controller shutdown state.");
        return Results.Json(new { error = "The controller could not save its shutdown state." },
            statusCode: StatusCodes.Status500InternalServerError);
    }

    context.Response.OnCompleted(() =>
    {
        app.Lifetime.StopApplication();
        return Task.CompletedTask;
    });
    return Results.NoContent();
});
app.MapPut("/api/controller/address", (HttpRequest request, ControllerAddressEdit edit) =>
    Handle(() => Results.Ok(controllerSettings.Update(edit, request))));
app.MapPut("/api/controller/language", (HttpRequest request, ControllerLanguageEdit edit) =>
    HandleEditor(request, () => Results.Ok(controllerSettings.UpdateLanguage(edit))));
app.MapGet("/api/player/controller-address", () => controllerSettings.Read());
// Older agents use the original Windows URLs to fetch the exact bytes named by their signed manifests.
app.MapMethods(windowsAgentInstallerPath, ["GET", "HEAD"],
    (bool? manual) => AgentDownload("application/octet-stream", "CastMeNow.PlayerAgent-win-x64.msi", manual == true
        ? [manualWindowsAgent + ".msi", "CastMeNow.PlayerAgent-win-x64-1.3.3.msi", "update-windows-x64.msi", "CastMeNow.PlayerAgent-win-x64-1.2.0.msi"]
        : ["update-windows-x64.msi", "CastMeNow.PlayerAgent-win-x64-1.2.0.msi"]));
app.MapMethods(windowsAgentDownloadPath, ["GET", "HEAD"],
    (bool? manual) => AgentDownload("application/zip", "CastMeNow.PlayerAgent-win-x64.zip", manual == true
        ? [manualWindowsAgent + ".zip", "CastMeNow.PlayerAgent-win-x64-1.3.3.zip", "CastMeNow.PlayerAgent-win-x64.zip"]
        : ["CastMeNow.PlayerAgent-win-x64.zip"]));
app.MapMethods(windowsAgentExePath, ["GET", "HEAD"],
    () => AgentDownload("application/octet-stream", "CastMeNow.PlayerAgent.exe", manualWindowsAgent + ".exe"));
// Linux scheduled updates use the unqualified URL and compare its version header.
app.MapMethods(linuxAgentDownloadPath, ["GET", "HEAD"], (HttpResponse response, bool? manual) =>
    LinuxAgentDownload(response, "x64", manual == true, "CastMeNow.PlayerAgent-linux-x64.tar.gz"));
app.MapMethods(linuxArmAgentDownloadPath, ["GET", "HEAD"], (HttpResponse response, bool? manual) =>
    LinuxAgentDownload(response, "arm64", manual == true));
app.MapPost("/api/controller/draft", (HttpRequest request) => Save(request, publish: false));
app.MapPost("/api/controller/publish", (HttpRequest request) => Save(request, publish: true));
app.MapGet("/api/controller/image/{id}", (string id) => Image(store.GetDraftImage(id)));
app.MapMethods("/api/controller/video/{id}", ["GET", "HEAD"], (string id) => VideoFile(store.GetVideoPath(id, published: false)));
app.MapGet("/api/controller/devices/{id}/local-info", async (string id, CancellationToken cancellationToken) =>
    (devices.Find(id) ?? devices.Find(id, isTv: true)) is { } device
        ? Results.Ok(await GetPlayerLocalInfo(device, cancellationToken, preview: true))
        : Results.NotFound(new { error = "Player not registered." }));
app.MapPut("/api/controller/devices/{id}", (string id, DeviceEdit edit) => Handle(() => devices.Update(id, edit) is { } device
    ? Results.Ok(device)
    : Results.NotFound(new { error = "Player not registered." })));
app.MapPut("/api/controller/devices/{id}/group", (HttpRequest request, string id, PlayerGroupAssignment edit) =>
    HandleEditor(request, () =>
    {
        lock (playerTargetsGate)
        {
            if (!IsRegisteredPlayer(id)) return Results.NotFound(new { error = "Player not registered." });
            return store.AssignPlayerGroup(id, edit.GroupId) ? Results.NoContent()
                : Results.NotFound(new { error = "Player group not found." });
        }
    }));

var groups = app.MapGroup("/api/controller/groups");
groups.MapGet("", () => store.GetPlayerGroups());
groups.MapPost("", (HttpRequest request, PlayerGroupEdit edit) =>
    HandleEditor(request, () => Results.Ok(store.CreatePlayerGroup(edit.Name))));
groups.MapPut("/{id}", (HttpRequest request, string id, PlayerGroupEdit edit) =>
    HandleEditor(request, () => store.RenamePlayerGroup(id, edit.Name) is { } updated ? Results.Ok(updated)
        : Results.NotFound(new { error = "Player group not found." })));
groups.MapDelete("/{id}", (HttpRequest request, string id) =>
    HandleEditor(request, () => store.DeletePlayerGroup(id) ? Results.NoContent()
        : Results.NotFound(new { error = "Player group not found." })));

var projects = app.MapGroup("/api/controller/projects");
projects.MapGet("", () => store.GetProjects());
projects.MapPost("", (ProjectCreate edit) => Handle(() => Results.Ok(store.CreateProject(edit))));
projects.MapGet("/{id}", (string id) => ProjectResult(store.GetProject(id)));
projects.MapPut("/{id}", (string id, ProjectEdit edit) => Handle(() => ProjectResult(store.SaveProject(id, edit))));
projects.MapPost("/{id}/copy", (HttpRequest request, string id, ProjectCreate edit) =>
    HandleEditor(request, () => ProjectResult(store.CopyProject(id, edit))));
projects.MapDelete("/{id}", (HttpContext context, string id) =>
{
    if (!HasEditorHeader(context.Request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    return store.DeleteProject(id) switch
    {
        ProjectDeletion.Deleted => Results.NoContent(),
        ProjectDeletion.Published => Results.Conflict(new { error = "Publish another project before deleting the current one." }),
        _ => Results.NotFound(new { error = "Project not found." })
    };
});
projects.MapPost("/{id}/publish", async (string id, HttpRequest request) =>
{
    // JSON and a custom editor header both require a browser CORS preflight off-origin.
    if (!request.HasJsonContentType() && !HasEditorHeader(request))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    PublishTarget? target = null;
    if (request.HasJsonContentType() && request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
    {
        try
        {
            target = await request.ReadFromJsonAsync<PublishTarget>(request.HttpContext.RequestAborted);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "Choose all devices, a player group, or one registered player." });
        }
    }

    if (target?.TargetType is not (null or "all") && !HasEditorHeader(request))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    return Handle(() =>
    {
        lock (playerTargetsGate)
        {
            if (target is { TargetType: "device", TargetId: not null } && !IsRegisteredPlayer(target.TargetId))
                return Results.NotFound(new { error = "Player not registered." });
            return ProjectResult(store.PublishProject(id, target));
        }
    });
});
projects.MapPost("/{id}/media", (string id, HttpRequest request) => UploadProjectMedia(id, request));
projects.MapMethods("/{id}/media/{assetId}", ["GET", "HEAD"],
    (string id, string assetId, HttpResponse response) => ProjectMedia(store.GetProjectMedia(id, assetId), response));

projects.MapPost("/{id}/export/screensaver", async (string id, HttpContext context) =>
{
    if (!HasEditorHeader(context.Request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (!context.Request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
    try
    {
        var edit = await context.Request.ReadFromJsonAsync<ProjectEdit>(context.RequestAborted);
        if (edit is null) return Results.BadRequest(new { error = "Choose a project to export." });
        var project = store.PrepareScreenSaver(id, edit, controllerSettings.Read().DefaultLanguage);
        return project is null ? Results.NotFound(new { error = "Project not found." })
            : await ScreenSaverExport.DownloadAsync(project, app.Environment, context, app.Logger);
    }
    catch (JsonException)
    {
        return Results.BadRequest(new { error = "The screen saver project is invalid." });
    }
    catch (ArgumentException error)
    {
        return Results.BadRequest(new { error = error.Message });
    }
});

app.MapMethods("/api/player/agent-update", ["GET", "HEAD"], () => AgentUpdate("update-windows-x64.json"));
app.MapMethods("/api/player/portable-agent-update", ["GET", "HEAD"], () => AgentUpdate("update-windows-zip.json"));
app.MapGet("/api/player/loop", (string? deviceId, bool? localSlides, bool? birthdaySlides, bool? eventEmployeeSlides,
    bool? webpageSlides, bool? weatherTrafficSlides, bool? calendarSlides) =>
{
    var device = devices.Find(deviceId);
    return store.GetPublishedLoop(device?.RotationDegrees ?? 0, device?.LocationRevision ?? 0, localSlides == true,
        device?.Country, birthdaySlides: birthdaySlides == true, eventEmployeeSlides: eventEmployeeSlides == true,
        deviceId: device?.DeviceId, defaultLanguage: controllerSettings.Read().DefaultLanguage,
        webpageSlides: webpageSlides == true, weatherTrafficSlides: weatherTrafficSlides == true, calendarSlides: calendarSlides == true);
});
app.MapGet("/api/player/calendars/{id}", async (string id, string? deviceId, HttpContext context, CancellationToken cancellationToken) =>
{
    var device = devices.Find(deviceId);
    if (device is null && (!string.IsNullOrEmpty(deviceId) || !IsLocalOperator(context, controllerSettings.Read().Address))) return Results.NotFound();
    if (!calendars.HasSource(id) || !store.IsCalendarSourcePublished(id, device?.DeviceId)) return Results.NotFound();
    return Results.Ok(await calendars.GetAgendaAsync(id, cancellationToken));
});
app.MapGet("/api/player/local-info", async (string? deviceId, CancellationToken cancellationToken) =>
    await GetPlayerLocalInfo(devices.Find(deviceId), cancellationToken));
app.MapGet("/api/player/image/{id}", (string id) => Image(store.GetPublishedImage(id)));
app.MapMethods("/api/player/video/{id}", ["GET", "HEAD"], (string id) => VideoFile(store.GetVideoPath(id, published: true)));
app.MapMethods("/api/player/media/{id}", ["GET", "HEAD"],
    (string id, HttpResponse response) => ProjectMedia(store.GetPublishedProjectMedia(id), response));
app.MapPost("/api/player/register", (HttpContext context, DeviceRegistration registration) => Handle(() =>
{
    devices.Register(registration, PeerAddress(context)?.ToString());
    return Results.NoContent();
}));
app.MapPost("/api/player/check-in", (HttpContext context, PlayerCheckIn checkIn) => Handle(() =>
{
    store.CheckIn(checkIn.Version, browserOnly: checkIn.DeviceId is null);
    return checkIn.DeviceId is null || devices.CheckIn(checkIn, PeerAddress(context)?.ToString())
        ? Results.NoContent()
        : Results.NotFound(new { error = "Player not registered." });
}));

var tvPairing = new MyTvPairing(devices);
app.MapDelete("/api/controller/devices/{id}", (HttpRequest request, string id) => HandleEditor(request, () =>
{
    lock (playerTargetsGate)
    {
        if (!tvPairing.RemovePlayer(id)) return Results.NotFound(new { error = "Player not registered." });
        store.RemovePlayerTarget(id);
        return Results.NoContent();
    }
}));
app.MapGet("/mytv", () => Results.File(Path.Combine(app.Environment.WebRootPath, "player", "index.html"),
    "text/html; charset=utf-8"));
app.MapPost("/api/controller/pair-tv", (HttpContext context, TvPairApproval approval) =>
    HasEditorHeader(context.Request) ? tvPairing.Approve(context, approval.Code) : Results.StatusCode(StatusCodes.Status403Forbidden));

var tvPlayer = app.MapGroup(MyTvPairing.ApiPath);
tvPlayer.MapPost("/session", (HttpContext context) => tvPairing.Session(context, PeerAddress(context)?.ToString()));
tvPlayer.MapGet("/loop", (HttpContext context, bool? birthdaySlides, bool? eventEmployeeSlides, bool? webpageSlides,
    bool? weatherTrafficSlides, bool? calendarSlides) => tvPairing.FindDevice(context.Request) is { } tv
    ? Results.Ok(store.GetPublishedLoop(tv.RotationDegrees, tv.LocationRevision, localSlides: true, tv.Country,
        birthdaySlides: birthdaySlides == true, eventEmployeeSlides: eventEmployeeSlides == true, deviceId: tv.DeviceId,
        defaultLanguage: controllerSettings.Read().DefaultLanguage,
        webpageSlides: webpageSlides == true, weatherTrafficSlides: weatherTrafficSlides == true, calendarSlides: calendarSlides == true))
    : Results.Unauthorized());
tvPlayer.MapGet("/calendars/{id}", async (string id, HttpContext context, CancellationToken cancellationToken) =>
{
    if (tvPairing.FindDevice(context.Request) is not { } tv) return Results.Unauthorized();
    return calendars.HasSource(id) && store.IsCalendarSourcePublished(id, tv.DeviceId)
        ? Results.Ok(await calendars.GetAgendaAsync(id, cancellationToken)) : Results.NotFound();
});
tvPlayer.MapGet("/local-info", async (HttpContext context, CancellationToken cancellationToken) =>
    tvPairing.FindDevice(context.Request) is { } tv
        ? Results.Ok(await GetPlayerLocalInfo(tv, cancellationToken))
        : Results.Unauthorized());
tvPlayer.MapPost("/check-in", (HttpContext context, PlayerCheckIn checkIn) => Handle(() =>
{
    if (tvPairing.FindDevice(context.Request) is not { } tv) return Results.Unauthorized();

    store.CheckIn(checkIn.Version, browserOnly: false);
    return devices.CheckIn(checkIn with { DeviceId = tv.DeviceId }, PeerAddress(context)?.ToString(), isTv: true)
        ? Results.NoContent()
        : Results.Unauthorized();
}));

await app.RunAsync();

async Task<LocalizedFeedSnapshot> GetPlayerLocalInfo(RegisteredDevice? device, CancellationToken cancellationToken, bool preview = false)
{
    var (weather, traffic) = preview ? (true, true) : store.GetPublishedLocalSlides(device?.DeviceId);
    if (string.IsNullOrEmpty(device?.Country) || string.IsNullOrEmpty(device.PostalCode) || (!weather && !traffic))
    {
        return new LocalizedFeedSnapshot(null, null, null);
    }

    return await feeds.GetAsync(device.Country, device.PostalCode, cancellationToken, includeWeather: weather, includeTraffic: traffic);
}

bool IsRegisteredPlayer(string id) => devices.Snapshot().Any(device => device.DeviceId == id);

async Task<IResult> Save(HttpRequest request, bool publish)
{
    try
    {
        LoopEdit? edit;
        IFormFile? video = null;
        if (request.HasJsonContentType())
        {
            edit = await request.ReadFromJsonAsync<LoopEdit>(request.HttpContext.RequestAborted);
        }
        else if (IsMultipart(request))
        {
            if (!HasEditorHeader(request)) return Results.StatusCode(StatusCodes.Status403Forbidden);

            var form = await ReadEditorForm(request);
            video = form.Files.GetFile("video");
            if (form.Files.Count != 1 || video is null || form["edit"].Count != 1)
            {
                return Results.BadRequest(new { error = "Send playlist edits and one MP4 file." });
            }

            edit = JsonSerializer.Deserialize<LoopEdit>(form["edit"].ToString(), JsonStateFile.Options);
        }
        else
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (edit is null) return Results.BadRequest(new { error = "Playlist edits are required." });
        var state = await store.Save(edit, video, publish, request.HttpContext.RequestAborted);
        return Results.Ok(GetControllerView(state));
    }
    catch (BadHttpRequestException exception)
    {
        return Results.Json(new { error = "The upload could not be read." }, statusCode: exception.StatusCode);
    }
    catch (InvalidDataException)
    {
        return Results.BadRequest(new { error = "The upload is invalid or exceeds 100 MiB." });
    }
    catch (JsonException)
    {
        return Results.BadRequest(new { error = "Playlist edits must be valid JSON." });
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}

async Task<IResult> UploadProjectMedia(string id, HttpRequest request)
{
    if (!HasEditorHeader(request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (!IsMultipart(request)) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

    try
    {
        var form = await ReadEditorForm(request);
        var file = form.Files.GetFile("file");
        if (form.Files.Count != 1 || file is null)
        {
            return Results.BadRequest(new { error = "Choose one image, MP4, or self-contained HTML file to upload." });
        }

        return ProjectResult(await store.UploadProjectAsset(id, file, request.HttpContext.RequestAborted));
    }
    catch (BadHttpRequestException exception)
    {
        return Results.Json(new { error = "The upload could not be read." }, statusCode: exception.StatusCode);
    }
    catch (InvalidDataException)
    {
        return Results.BadRequest(new { error = "The upload is invalid or exceeds 100 MiB." });
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}

static bool HasEditorHeader(HttpRequest request) => request.Headers["X-CastMeNow-Editor"] == "1";

static bool IsMultipart(HttpRequest request) =>
    request.HasFormContentType && request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) == true;

static Task<IFormCollection> ReadEditorForm(HttpRequest request)
{
    if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
    {
        bodySize.MaxRequestBodySize = maxMultipartRequestBytes;
    }

    return request.ReadFormAsync(request.HttpContext.RequestAborted);
}

static IResult ProjectResult(object? result) => result is null
    ? Results.NotFound(new { error = "Project not found." })
    : Results.Ok(result);

static IResult ProjectMedia(ProjectMediaFile? media, HttpResponse response)
{
    if (media is null) return Results.NotFound();
    if (media.ContentType == "text/html")
    {
        response.Headers.ContentSecurityPolicy = "sandbox allow-scripts allow-forms";
        return Results.File(media.Path, "text/html; charset=utf-8");
    }
    return Results.File(media.Path, media.ContentType, enableRangeProcessing: media.ContentType == "video/mp4");
}

object GetControllerView(ControllerState state)
{
    var registered = devices.Snapshot();
    var latestRegistered = registered.Where(device => device.Version.HasValue).MaxBy(device => device.LastSeenAt);
    var latestPlayer = latestRegistered is not null && (state.Player is null || latestRegistered.LastSeenAt > state.Player.LastSeenAt)
        ? new PlayerStatus(latestRegistered.Version!.Value, latestRegistered.LastSeenAt)
        : state.Player;
    return new
    {
        state.Draft,
        state.Published,
        Player = latestPlayer,
        Devices = registered,
        DevicePublications = registered.Select(device => new
        {
            device.DeviceId,
            Version = store.GetEffectivePublicationVersion(device.DeviceId)
        }).ToArray(),
        ControllerAddress = controllerSettings.Read().Address
    };
}

static IResult Handle(Func<IResult> action)
{
    try
    {
        return action();
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}

static IResult HandleEditor(HttpRequest request, Func<IResult> action) => HasEditorHeader(request)
    ? Handle(action)
    : Results.StatusCode(StatusCodes.Status403Forbidden);

static IResult CalendarAction(Func<IResult> action)
{
    try { return action(); }
    catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
    { return Results.BadRequest(new { error = "The controller could not securely save the calendar settings. Check the Windows account and data folder access." }); }
}

static IResult Image(Photo? photo) => photo is null
    ? Results.NotFound()
    : Results.Bytes(photo.Bytes, photo.ContentType);

static IResult VideoFile(string? path) => path is null
    ? Results.NotFound()
    : Results.File(path, "video/mp4", enableRangeProcessing: true);

static IResult AgentDownload(string contentType, string downloadName, params string[] fileNames)
{
    var path = fileNames.Select(AgentArtifactPath).FirstOrDefault(File.Exists);
    return path is not null
        ? Results.File(path, contentType, fileDownloadName: downloadName, enableRangeProcessing: true)
        : Results.NotFound(new { error = "This player package is not included in this controller build." });
}

static IResult LinuxAgentDownload(HttpResponse response, string architecture, bool manual, string? fallback = null)
{
    var stem = $"CastMeNow.PlayerAgent-linux-{architecture}";
    var manualFile = $"{stem}-{manualAgentVersion}.tar.gz";
    var version = manual && File.Exists(AgentArtifactPath(manualFile)) ? manualAgentVersion : linuxScheduledAgentVersion;
    var fileName = $"{stem}-{version}.tar.gz";
    if (File.Exists(AgentArtifactPath(fileName))) response.Headers["X-CastMeNow-Agent-Version"] = version;
    return AgentDownload("application/gzip", stem + ".tar.gz", fallback is null ? [fileName] : [fileName, fallback]);
}

static string AgentArtifactPath(string fileName) => Path.Combine(AppContext.BaseDirectory, "PlayerAgent", "dist", fileName);

static IResult AgentUpdate(string fileName)
{
    var path = AgentArtifactPath(fileName);
    return File.Exists(path) ? Results.File(path, "application/json") : Results.NotFound();
}

static bool IsLocalOperator(HttpContext context, string? configuredAddress)
{
    var address = PeerAddress(context);
    if (address is null) return false;

    var host = context.Request.Host.Host;
    var isLoopbackHost = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
    var isLoopbackPeer = IPAddress.IsLoopback(address);
    if (isLoopbackPeer && isLoopbackHost) return true;

    // The configured origin is an editor entry point only when the connection comes from this host.
    return (isLoopbackPeer || address.Equals(UnmapAddress(context.Connection.LocalIpAddress)))
        && Uri.TryCreate(configuredAddress, UriKind.Absolute, out var origin)
        && string.Equals(context.Request.Scheme, origin.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(host, HostString.FromUriComponent(origin).Host, StringComparison.OrdinalIgnoreCase)
        && (context.Request.Host.Port ?? (context.Request.IsHttps ? 443 : 80)) == origin.Port;
}

static IPAddress? PeerAddress(HttpContext context) => UnmapAddress(context.Connection.RemoteIpAddress);

static IPAddress? UnmapAddress(IPAddress? address) => address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address;

internal sealed record PlayerGroupEdit(string? Name);
internal sealed record PlayerGroupAssignment(string? GroupId);
