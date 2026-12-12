using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

internal sealed class ControllerSync(PlaybackCache cache, ILogger<ControllerSync> logger) : BackgroundService
{
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(5);
    private static readonly string? AgentVersion = typeof(ControllerSync).Assembly.GetName().Version?.ToString(3);
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = cache.Controller,
        Timeout = TimeSpan.FromSeconds(15)
    };
    private readonly string operatingSystem = $"{(OperatingSystem.IsWindows() ? "Windows" : "Linux")} ({RuntimeInformation.OSArchitecture})";
    private DisplayHardware hardware = DisplayHardware.Unknown;
    private long lastHardwareProbe;
    private ObservedDisplay? observation;

    public void Observe(DisplayCheckIn checkIn) => Volatile.Write(ref observation, new(checkIn, DateTimeOffset.UtcNow));

    public async Task<IResult> LocalInfo(HttpResponse playerResponse, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync($"/api/player/local-info?deviceId={cache.DeviceId:D}", cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var snapshot = await response.Content.ReadAsStringAsync(cancellationToken);
                if (response.Headers.Date is { } date)
                    playerResponse.Headers.Date = date.UtcDateTime.ToString("R", CultureInfo.InvariantCulture);
                return Results.Content(snapshot, "application/json");
            }
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    public async Task<IResult> CalendarInfo(string sourceId, HttpResponse playerResponse, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(sourceId, "N", out _) || cache.LocalPlaylist()?.Items?.Any(item =>
            item.Kind == "room-calendar" && string.Equals(item.CalendarSourceId, sourceId, StringComparison.Ordinal)) != true)
            return Results.NotFound();
        try
        {
            // Calendar values are proxied directly to the display and never written into the playback cache.
            using var response = await client.GetAsync($"/api/player/calendars/{sourceId}?deviceId={cache.DeviceId:D}", cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var snapshot = await response.Content.ReadAsStringAsync(cancellationToken);
                if (response.Headers.Date is { } date)
                    playerResponse.Headers.Date = date.UtcDateTime.ToString("R", CultureInfo.InvariantCulture);
                return Results.Content(snapshot, "application/json");
            }
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return Results.NotFound();
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? lastError = null;
        using var timer = new PeriodicTimer(SyncInterval);
        try
        {
            do
            {
                try
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    deadline.CancelAfter(TimeSpan.FromMinutes(2));
                    await Sync(deadline.Token);
                    if (lastError is not null) logger.LogInformation("Connected to the controller.");
                    lastError = null;
                }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested && error is
                    HttpRequestException or IOException or JsonException or InvalidDataException or OperationCanceledException)
                {
                    if (error.Message != lastError)
                    {
                        logger.LogWarning("Controller sync will retry. {Message}", error.Message);
                        lastError = error.Message;
                    }
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task Sync(CancellationToken cancellationToken)
    {
        if (lastHardwareProbe == 0 || Stopwatch.GetElapsedTime(lastHardwareProbe) >= TimeSpan.FromMinutes(1))
        {
            hardware = OperatingSystem.IsWindows() ? WindowsDisplay.Read() : await LinuxDisplay.Read(cancellationToken);
            lastHardwareProbe = Stopwatch.GetTimestamp();
        }

        using var registrationResult = await client.PostAsJsonAsync("/api/player/register", new
        {
            cache.DeviceId,
            MachineName = Environment.MachineName,
            OperatingSystem = operatingSystem,
            AgentVersion,
            hardware.DisplayModel,
            hardware.ActiveWidth,
            hardware.ActiveHeight
        }, cancellationToken);
        registrationResult.EnsureSuccessStatusCode();

        var playlist = await client.GetFromJsonAsync<Playlist>(
            $"/api/player/loop?deviceId={cache.DeviceId:D}&localSlides=true&birthdaySlides=true&eventEmployeeSlides=true&webpageSlides=true&weatherTrafficSlides=true&calendarSlides=true", cancellationToken)
            ?? throw new InvalidDataException("The controller returned an empty playlist.");
        if (await cache.Update(client, playlist, cancellationToken))
        {
            logger.LogInformation("Downloaded playlist version {Version}.", playlist.Version);
        }

        var display = Volatile.Read(ref observation);
        if (display is not null && DateTimeOffset.UtcNow - display.Timestamp < TimeSpan.FromSeconds(30))
        {
            var checkIn = display.CheckIn;
            using var checkInResult = await client.PostAsJsonAsync("/api/player/check-in", new
            {
                cache.DeviceId,
                checkIn.Version,
                AgentVersion,
                checkIn.ScreenWidth,
                checkIn.ScreenHeight,
                checkIn.ViewportWidth,
                checkIn.ViewportHeight,
                checkIn.DevicePixelRatio,
                hardware.DisplayModel,
                hardware.ActiveWidth,
                hardware.ActiveHeight
            }, cancellationToken);
            checkInResult.EnsureSuccessStatusCode();
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        client.Dispose();
    }
}

internal sealed record DisplayCheckIn(int Version, int? ScreenWidth, int? ScreenHeight, int? ViewportWidth, int? ViewportHeight,
    double? DevicePixelRatio);
internal sealed record ObservedDisplay(DisplayCheckIn CheckIn, DateTimeOffset Timestamp);
