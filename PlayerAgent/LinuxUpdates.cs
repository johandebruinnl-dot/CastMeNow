using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

internal sealed record LinuxUpdateSchedule(TimeOnly[] Times, TimeZoneInfo Zone)
{
    public static LinuxUpdateSchedule Parse(string? times, string? zoneId)
    {
        var entries = times?.Split(',', StringSplitOptions.TrimEntries);
        if (entries is not { Length: 1 or 2 })
            throw new ArgumentException("Set --linux-update-times to one or two HH:mm times.");

        var schedule = new TimeOnly[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            if (!TimeOnly.TryParseExact(entries[index], "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out schedule[index]))
                throw new ArgumentException("Use HH:mm for scheduled Linux update times.");
        }
        if (schedule.Length == 2 && schedule[0] == schedule[1])
            throw new ArgumentException("Choose different times for the two Linux update checks.");

        try
        {
            return new LinuxUpdateSchedule(schedule, zoneId is null ? TimeZoneInfo.Local
                : TimeZoneInfo.FindSystemTimeZoneById(zoneId));
        }
        catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new ArgumentException("Use a valid time zone such as Europe/Berlin for --linux-update-time-zone.", error);
        }
    }

    public DateTimeOffset NextCheck(DateTimeOffset now)
    {
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Zone).DateTime);
        while (true)
        {
            DateTimeOffset? next = null;
            foreach (var time in Times)
            {
                var localTime = localDate.ToDateTime(time);
                if (Zone.IsInvalidTime(localTime)) continue;
                var check = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localTime, Zone));
                if (check > now && (next is null || check < next)) next = check;
            }
            if (next is { } scheduled) return scheduled;
            localDate = localDate.AddDays(1);
        }
    }
}

[SupportedOSPlatform("linux")]
internal sealed class LinuxUpdates(PlaybackCache cache, LinuxUpdateSchedule schedule, IHostApplicationLifetime lifetime,
    ILogger<LinuxUpdates> logger) : BackgroundService
{
    private const string AgentName = "CastMeNow.PlayerAgent";
    private const string VersionHeader = "X-CastMeNow-Agent-Version";
    private const string DownloadPath = "/api/controller/agent-downloads/linux-x64";
    private const long MaxExecutableBytes = 256 * 1024 * 1024;
    private const int MaxReadmeBytes = 64 * 1024;
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private static readonly Version CurrentVersion = new(typeof(LinuxUpdates).Assembly.GetName().Version!.ToString(3));
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        BaseAddress = cache.Controller,
        Timeout = TimeSpan.FromSeconds(30)
    };

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint EffectiveUserId();

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int Link([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);

    public static bool SupportsCurrentUser() =>
        RuntimeInformation.ProcessArchitecture == Architecture.X64 && EffectiveUserId() != 0;

    public static bool TryPromoteRunningTrial(ILogger logger)
    {
        if (Environment.ProcessPath is not { } path || Path.GetFileName(path) != AgentName + ".trial")
            return true;

        try
        {
            var directory = InstallDirectory();
            if (path != Path.Combine(directory, AgentName + ".trial")) return true;
            var promotion = Path.Combine(directory, $".promote-{Guid.NewGuid():N}");
            // The .NET bundle uses its original pathname to load assemblies on demand.
            if (Link(path, promotion) != 0)
                throw new IOException("Could not link the Linux player trial.",
                    new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()));
            try
            {
                File.Move(promotion, Path.Combine(directory, AgentName), overwrite: true);
            }
            finally
            {
                File.Delete(promotion);
            }
            logger.LogInformation("Linux player {Version} passed startup and is now installed.", CurrentVersion);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogError("Could not activate the Linux player update. {Message}", error.Message);
            return false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var now = DateTimeOffset.UtcNow;
                var next = schedule.NextCheck(now);
                logger.LogInformation("Next Linux player update check at {NextCheck:O}.",
                    TimeZoneInfo.ConvertTime(next, schedule.Zone));
                await Task.Delay(next - now, stoppingToken);

                try
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    deadline.CancelAfter(TimeSpan.FromMinutes(5));
                    if (await InstallAvailableUpdate(deadline.Token))
                    {
                        lifetime.StopApplication();
                        return;
                    }
                }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested &&
                    error is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or
                    OperationCanceledException or System.ComponentModel.Win32Exception)
                {
                    logger.LogWarning("Linux player update check failed. {Message}", error.Message);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task<bool> InstallAvailableUpdate(CancellationToken cancellationToken)
    {
        using var head = new HttpRequestMessage(HttpMethod.Head, DownloadPath);
        using var response = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (ReadVersion(response) is not { } available)
        {
            logger.LogInformation("The controller has not advertised a Linux player update.");
            return false;
        }
        if (available <= CurrentVersion)
        {
            logger.LogInformation("Linux player {Version} is current.", CurrentVersion.ToString(3));
            return false;
        }

        var directory = InstallDirectory();
        Directory.CreateDirectory(directory, OwnerOnly);
        var staging = Path.Combine(directory, $".update-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging, OwnerOnly);
        try
        {
            var tar = Path.Combine(staging, "player.tar");
            using var download = await client.GetAsync(DownloadPath, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            download.EnsureSuccessStatusCode();
            if (ReadVersion(download) != available)
                throw new InvalidDataException("The controller changed the advertised version during download.");
            if (download.Content.Headers.ContentLength is > MaxExecutableBytes + 1024 * 1024)
                throw new InvalidDataException("The Linux player download exceeds the size limit.");

            await using (var compressed = await download.Content.ReadAsStreamAsync(cancellationToken))
            await using (var gzip = new GZipStream(compressed, CompressionMode.Decompress))
            await using (var archive = File.Create(tar))
                await CopyBounded(gzip, archive, MaxExecutableBytes + 1024 * 1024, cancellationToken);

            var candidate = Path.Combine(staging, AgentName);
            await ExtractAgent(tar, candidate, cancellationToken);
            if (await ReadExecutableVersion(candidate, staging, cancellationToken) != available.ToString(3))
                throw new InvalidDataException("The downloaded Linux player version does not match the controller.");

            File.Move(candidate, Path.Combine(directory, AgentName + ".next"), overwrite: true);
            logger.LogInformation("Prepared Linux player {Version}. The player will restart to try it.", available);
            return true;
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string InstallDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!Path.IsPathFullyQualified(home)) throw new IOException("The Linux player user has no home directory.");
        return Path.Combine(home, ".local", "lib", "CastMeNow", "PlayerAgent");
    }

    private static Version? ReadVersion(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(VersionHeader, out var values)) return null;
        var headers = values.ToArray();
        if (headers.Length != 1 || !Version.TryParse(headers[0], out var version)
            || version.Build < 0 || version.Revision != -1 || version.ToString(3) != headers[0])
            throw new InvalidDataException("The controller returned an invalid Linux player version.");
        return version;
    }

    private static async Task ExtractAgent(string tar, string candidate, CancellationToken cancellationToken)
    {
        await using var archive = File.OpenRead(tar);
        await using var reader = new TarReader(archive);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.GetNextEntryAsync(cancellationToken: cancellationToken) is { } entry)
        {
            var name = entry.Name.StartsWith("./", StringComparison.Ordinal) ? entry.Name[2..] : entry.Name;
            if (name is not (AgentName or "README.md") || !seen.Add(name)
                || entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                throw new InvalidDataException("Unexpected file in the Linux player archive.");
            if (name == "README.md")
            {
                if (entry.Length > MaxReadmeBytes) throw new InvalidDataException("The player README exceeds the size limit.");
                continue;
            }

            var executable = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if (entry.Length is < 20 or > MaxExecutableBytes || (entry.Mode & executable) == 0 || entry.DataStream is not { } data)
                throw new InvalidDataException("Invalid executable in the Linux player archive.");
            var header = new byte[20];
            await data.ReadExactlyAsync(header, cancellationToken);
            if (!header.AsSpan(0, 6).SequenceEqual("\u007fELF\u0002\u0001"u8)
                || header[18] != 0x3e || header[19] != 0)
                throw new InvalidDataException("Expected a Linux x64 executable.");

            await using var output = File.Create(candidate);
            File.SetUnixFileMode(candidate, OwnerOnly);
            await output.WriteAsync(header, cancellationToken);
            await CopyBounded(data, output, MaxExecutableBytes - header.Length, cancellationToken);
            output.Flush(flushToDisk: true);
        }
        if (!seen.Contains(AgentName)) throw new InvalidDataException("The Linux player executable is missing.");
    }

    private static async Task CopyBounded(Stream source, Stream destination, long maximum, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0) return;
            total += read;
            if (total > maximum) throw new InvalidDataException("The Linux player archive exceeds the size limit.");
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }

    private static async Task<string> ReadExecutableVersion(string candidate, string staging, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var start = new ProcessStartInfo(candidate)
        {
            WorkingDirectory = staging,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("--version");
        start.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(staging, ".net");
        using var process = Process.Start(start) ?? throw new IOException("Could not start the downloaded Linux player.");
        try
        {
            var output = ReadVersionOutput(process.StandardOutput, deadline.Token);
            var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
            await Task.WhenAll(output, error, process.WaitForExitAsync(deadline.Token));
            if (process.ExitCode != 0) throw new IOException("The downloaded Linux player could not report its version.");
            return await output;
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
        }
    }

    private static async Task<string> ReadVersionOutput(StreamReader output, CancellationToken cancellationToken)
    {
        var buffer = new char[64];
        var read = await output.ReadBlockAsync(buffer, cancellationToken);
        if (read < buffer.Length) return new string(buffer, 0, read).TrimEnd('\r', '\n');

        await output.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
        throw new InvalidDataException("The downloaded Linux player returned invalid version output.");
    }

    public override void Dispose()
    {
        client.Dispose();
        base.Dispose();
    }
}
