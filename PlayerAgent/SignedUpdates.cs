using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class SignedUpdates(Uri controller, string dataDirectory, ILogger<SignedUpdates> logger,
    IHostApplicationLifetime lifetime, PortableLaunch? portable = null) : BackgroundService
{
    private const string TrustRoot = "Updates/public-key.pem";
    private const int MaxManifestBytes = 4096;
    private const long MaxPackageBytes = 256 * 1024 * 1024;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(30);
    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    private readonly string updatesDirectory = Path.Combine(dataDirectory, "updates");

    public static bool HasTrustRoot => typeof(SignedUpdates).Assembly.GetManifestResourceInfo(TrustRoot) is not null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (typeof(SignedUpdates).Assembly.GetName().Version is not { } runningVersion)
        {
            return;
        }

        using var key = RSA.Create();
        try
        {
            ImportTrustRoot(key);
        }
        catch (Exception error) when (error is ArgumentException or CryptographicException)
        {
            logger.LogWarning("Player updates are disabled because the embedded public key is invalid.");
            return;
        }

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = controller };
        try
        {
            // Give Windows Installer time to finish the installation that started this agent.
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            using var timer = new PeriodicTimer(PollInterval);
            do
            {
                try
                {
                    await Check(client, key, runningVersion, stoppingToken);
                }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested && error is
                    HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
                    Win32Exception or CryptographicException or OperationCanceledException)
                {
                    logger.LogWarning("Player update will retry. {Message}", error.Message);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task Check(HttpClient client, RSA key, Version runningVersion, CancellationToken stoppingToken)
    {
        if (portable is not null)
        {
            PortableUpdate.CleanCompletedHelper(updatesDirectory);
        }

        var attemptPath = Path.Combine(updatesDirectory, "attempt.json");
        if (File.Exists(attemptPath))
        {
            var previous = JsonSerializer.Deserialize<UpdateAttempt>(await File.ReadAllTextAsync(attemptPath, stoppingToken));
            if (previous is null || previous.RetryAfter > DateTimeOffset.UtcNow || InstallerIsRunning(previous))
            {
                return;
            }
        }

        using var transfer = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        transfer.CancelAfter(TimeSpan.FromMinutes(5));
        var manifest = await GetManifest(client, key, runningVersion, portable is not null, transfer.Token);
        if (manifest is null)
        {
            return;
        }

        Directory.CreateDirectory(updatesDirectory);
        var attempt = new UpdateAttempt(DateTimeOffset.UtcNow + RetryDelay);
        SaveAttempt(attemptPath, attempt);

        var stagedPath = Path.Combine(updatesDirectory, "player-update.download");
        var packagePath = Path.Combine(updatesDirectory, portable is null ? "player-update.msi" : PortableUpdate.PackageName);
        try
        {
            await DownloadVerified(client, manifest, stagedPath, portable is not null, transfer.Token);
            File.Move(stagedPath, packagePath, overwrite: true);
        }
        finally
        {
            File.Delete(stagedPath);
        }

        stoppingToken.ThrowIfCancellationRequested();
        using var installer = portable is null
            ? StartInstaller(packagePath)
            : await PortableUpdate.Prepare(portable, updatesDirectory, manifest, stoppingToken);
        try
        {
            SaveAttempt(attemptPath, attempt with
            {
                InstallerId = installer.Id,
                InstallerStartedAt = installer.StartTime.ToUniversalTime()
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            // The retry deadline is already on disk, including if the installer stops this process during upgrade.
            logger.LogDebug("Could not record the installer process. {Message}", error.Message);
        }

        if (portable is not null)
        {
            lifetime.StopApplication();
            return;
        }

        await installer.WaitForExitAsync(stoppingToken);
        if (installer.ExitCode != 0)
        {
            logger.LogWarning("Windows Installer returned {ExitCode} while updating to {Version}.", installer.ExitCode, manifest.Version);
        }
    }

    internal static void ImportTrustRoot(RSA key)
    {
        using var pem = typeof(SignedUpdates).Assembly.GetManifestResourceStream(TrustRoot)
            ?? throw new CryptographicException("Missing embedded update key.");
        using var reader = new StreamReader(pem);
        key.ImportFromPem(reader.ReadToEnd());
    }

    private static async Task<UpdateManifest?> GetManifest(HttpClient client, RSA key, Version runningVersion, bool portable,
        CancellationToken token)
    {
        var route = portable ? "/api/player/portable-agent-update" : "/api/player/agent-update";
        using var response = await client.GetAsync(route, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[MaxManifestBytes + 1];
        var length = await body.ReadAtLeastAsync(buffer, buffer.Length, false, token);
        if (length > MaxManifestBytes)
        {
            throw new InvalidDataException("The player update manifest is too large.");
        }

        return VerifyManifest(JsonSerializer.Deserialize<UpdateManifest>(buffer.AsSpan(0, length), ManifestJson),
            key, runningVersion, portable);
    }

    internal static UpdateManifest? VerifyManifest(UpdateManifest? manifest, RSA key, Version runningVersion, bool portable)
    {
        if (manifest is null || !Version.TryParse(manifest.Version, out var version) || version.Build < 0
            || version.Revision != -1 || version.ToString(3) != manifest.Version
            || version.Major > 255 || version.Minor > 255 || version.Build > 65535
            || manifest.Length is <= 0 or > MaxPackageBytes
            || manifest.Sha256 is not { Length: 64 } || !manifest.Sha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
            || manifest.Signature is null)
        {
            throw new InvalidDataException("The player update manifest is invalid.");
        }

        if (version <= runningVersion)
        {
            return null;
        }

        var signature = new byte[key.KeySize / 8];
        var format = portable ? "ZIP" : "MSI";
        var signedText = FormattableString.Invariant(
            $"CastMeNow Windows {format} update v1\n{manifest.Version}\n{manifest.Length}\n{manifest.Sha256}\n");
        if (!Convert.TryFromBase64String(manifest.Signature, signature, out var bytesWritten)
            || bytesWritten != signature.Length
            || !key.VerifyData(Encoding.UTF8.GetBytes(signedText), signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        {
            throw new InvalidDataException("The player update signature is invalid.");
        }

        return manifest;
    }

    private static async Task DownloadVerified(HttpClient client, UpdateManifest manifest, string path, bool portable,
        CancellationToken token)
    {
        var route = portable ? "/api/controller/agent-downloads/windows-x64" : "/api/controller/agent-downloads/windows-msi";
        using var response = await client.GetAsync(route, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.OK
            || (response.Content.Headers.ContentLength is { } length && length != manifest.Length))
        {
            throw new InvalidDataException("The player update does not match the signed package size.");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var target = File.Create(path);
        var buffer = new byte[64 * 1024];
        var remaining = manifest.Length;
        int read;
        while ((read = await source.ReadAsync(buffer, token)) != 0)
        {
            if (read > remaining)
            {
                throw new InvalidDataException("The player update exceeds the signed package size.");
            }

            remaining -= read;
            hash.AppendData(buffer, 0, read);
            await target.WriteAsync(buffer.AsMemory(0, read), token);
        }

        if (remaining != 0 || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(manifest.Sha256)))
        {
            throw new InvalidDataException("The player update does not match the signed package.");
        }

        target.Flush(flushToDisk: true);
    }

    private static void SaveAttempt(string path, UpdateAttempt attempt)
    {
        var staged = path + ".tmp";
        try
        {
            using (var file = File.Create(staged))
            {
                JsonSerializer.Serialize(file, attempt);
                file.Flush(flushToDisk: true);
            }
            File.Move(staged, path, overwrite: true);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    private static bool InstallerIsRunning(UpdateAttempt attempt)
    {
        if (attempt.InstallerId is not { } id || attempt.InstallerStartedAt is not { } startedAt)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited && process.StartTime.ToUniversalTime() == startedAt;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    private static Process StartInstaller(string packagePath)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "/i", packagePath, "/qn", "/norestart" })
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start) ?? throw new IOException("Windows Installer did not start.");
    }

    private sealed record UpdateAttempt(DateTimeOffset RetryAfter, int? InstallerId = null, DateTime? InstallerStartedAt = null);
}

internal sealed record UpdateManifest(string Version, long Length, string Sha256, string Signature);
