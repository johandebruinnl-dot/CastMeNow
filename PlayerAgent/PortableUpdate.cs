using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

internal static class PortableUpdate
{
    internal const string PackageName = "portable-update.zip";
    private const string AgentName = "CastMeNow.PlayerAgent.exe";
    private const string HelperName = "portable-update-helper.exe";
    private const string PlanName = "portable-update-plan.json";
    private const string ReadyVariable = "CASTMENOW_PORTABLE_UPDATE_READY";
    private const long MaxExecutableBytes = 256 * 1024 * 1024;
    private static readonly TimeSpan PreparationLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(30);

    private static bool Enabled
    {
        get
        {
#if CASTMENOW_PORTABLE_UPDATES
            return OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64;
#else
            return false;
#endif
        }
    }

    internal static PortableLaunch? Capture(string[] arguments)
    {
        var executable = Environment.ProcessPath;
        return Enabled && executable is not null && IsAgentPath(executable)
            ? new PortableLaunch(executable, Environment.CurrentDirectory, arguments)
            : null;
    }

    internal static Guid? TakeReadyToken()
    {
        if (!Enabled || Environment.GetEnvironmentVariable(ReadyVariable) is not { } value)
        {
            return null;
        }

        Environment.SetEnvironmentVariable(ReadyVariable, null);
        return Guid.TryParseExact(value, "N", out var token) ? token : null;
    }

    internal static void SignalReady(string dataDirectory, Guid token)
    {
        var directory = Path.Combine(dataDirectory, "updates");
        if (!File.Exists(Path.Combine(directory, PlanName))) return;
        var marker = ReadyPath(directory, token);
        File.WriteAllText(marker + ".tmp", typeof(PortableUpdate).Assembly.GetName().Version!.ToString(3));
        File.Move(marker + ".tmp", marker, overwrite: true);
    }

    internal static void CleanCompletedHelper(string directory)
    {
        if (!File.Exists(Path.Combine(directory, PlanName)))
        {
            TryDelete(Path.Combine(directory, HelperName));
        }
    }

    internal static async Task<Process> Prepare(PortableLaunch launch, string directory, UpdateManifest manifest,
        CancellationToken cancellationToken)
    {
        var helper = Path.Combine(directory, HelperName);
        var planPath = Path.Combine(directory, PlanName);
        using var current = Process.GetCurrentProcess();
        var plan = new UpdatePlan(launch, current.Id, current.StartTime.ToUniversalTime(), Guid.NewGuid(), manifest);
        Process? process = null;
        try
        {
            File.Copy(launch.Executable, helper, overwrite: true);
            File.WriteAllText(planPath, JsonSerializer.Serialize(plan));
            process = Start(helper, launch.WorkingDirectory, ["--apply-portable-update", planPath]);
            if (!await WaitForMarker(PreparedPath(directory, plan.Token), process, PreparationLimit, cancellationToken))
            {
                throw new IOException("The portable update helper could not prepare the replacement.");
            }
            return process;
        }
        catch
        {
            if (process is not null)
            {
                using (process) Stop(process);
            }
            TryDelete(planPath);
            TryDelete(helper);
            TryDelete(StagedPath(plan));
            TryDelete(PreparedPath(directory, plan.Token));
            throw;
        }
    }

    internal static async Task<int> Apply(string planPath)
    {
        if (!Enabled || !Path.IsPathFullyQualified(planPath) || Path.GetFileName(planPath) != PlanName
            || Path.GetDirectoryName(planPath) is not { } directory
            || !SamePath(Environment.ProcessPath, Path.Combine(directory, HelperName)))
        {
            return 1;
        }

        UpdatePlan? plan = null;
        try
        {
            plan = JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(planPath))
                ?? throw new InvalidDataException("The portable update plan is missing.");
            if (plan.Launch is not { Arguments: not null } || !IsAgentPath(plan.Launch.Executable)
                || !Path.IsPathFullyQualified(plan.Launch.WorkingDirectory)
                || !Directory.Exists(plan.Launch.WorkingDirectory))
            {
                throw new InvalidDataException("The portable update does not identify an existing player.");
            }

            using var parent = Process.GetProcessById(plan.ParentId);
            using var current = Process.GetCurrentProcess();
            if (parent.StartTime.ToUniversalTime() != plan.ParentStartedAt || parent.SessionId != current.SessionId
                || !SamePath(parent.MainModule?.FileName, plan.Launch.Executable))
            {
                throw new InvalidDataException("The portable update parent process does not match.");
            }

            using var key = RSA.Create();
            SignedUpdates.ImportTrustRoot(key);
            if (SignedUpdates.VerifyManifest(plan.Manifest, key, typeof(PortableUpdate).Assembly.GetName().Version!, portable: true) is null)
            {
                throw new InvalidDataException("The portable update version is not newer.");
            }

            var executableHash = Extract(Path.Combine(directory, PackageName), StagedPath(plan), plan.Manifest);
            File.WriteAllText(PreparedPath(directory, plan.Token), string.Empty);
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1)))
            {
                await parent.WaitForExitAsync(deadline.Token);
            }

            await ReplaceAndRestart(plan, directory, executableHash);
            WriteResult(directory, $"Updated to {plan.Manifest.Version}.");
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or Win32Exception or CryptographicException or JsonException
            or OperationCanceledException or NotSupportedException)
        {
            WriteResult(directory, error.Message);
            return 1;
        }
        finally
        {
            if (plan?.Launch?.Executable is { } executable && IsAgentPath(executable))
            {
                TryDelete(StagedPath(plan));
                TryDelete(PreparedPath(directory, plan.Token));
                TryDelete(ReadyPath(directory, plan.Token));
                TryDelete(ReadyPath(directory, plan.Token) + ".tmp");
            }
            TryDelete(planPath);
            TryDelete(Path.Combine(directory, PackageName));
        }
    }

    private static byte[] Extract(string archivePath, string stagedPath, UpdateManifest manifest)
    {
        using var input = File.Open(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length != manifest.Length
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(input), Convert.FromHexString(manifest.Sha256)))
        {
            throw new InvalidDataException("The portable archive no longer matches its signature.");
        }

        input.Position = 0;
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        var executables = archive.Entries.Where(entry => string.Equals(entry.FullName, AgentName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (executables.Length != 1 || executables[0].FullName != AgentName || executables[0].Length is <= 0 or > MaxExecutableBytes)
        {
            throw new InvalidDataException("The portable archive must contain one top-level player executable.");
        }

        using var source = executables[0].Open();
        using var target = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var remaining = executables[0].Length;
        var buffer = new byte[64 * 1024];
        int count;
        while ((count = source.Read(buffer)) != 0)
        {
            if (count > remaining) throw new InvalidDataException("The portable executable exceeds its declared length.");
            hash.AppendData(buffer, 0, count);
            target.Write(buffer, 0, count);
            remaining -= count;
        }
        if (remaining != 0) throw new InvalidDataException("The portable executable is incomplete.");
        target.Flush(flushToDisk: true);
        return hash.GetHashAndReset();
    }

    private static async Task ReplaceAndRestart(UpdatePlan plan, string directory, byte[] executableHash)
    {
        var launch = plan.Launch;
        var staged = StagedPath(plan);
        var backup = launch.Executable + $".{plan.Token:N}.previous";
        Process? next = null;
        try
        {
            File.Replace(staged, launch.Executable, backup);
            using (var installed = File.Open(launch.Executable, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(installed), executableHash))
                {
                    throw new InvalidDataException("The replacement executable changed after extraction.");
                }
                next = Start(launch.Executable, launch.WorkingDirectory, launch.Arguments, plan.Token);
            }
            var ready = ReadyPath(directory, plan.Token);
            if (!await WaitForMarker(ready, next, StartupLimit, CancellationToken.None)
                || File.ReadAllText(ready) != plan.Manifest.Version)
            {
                throw new IOException("The replacement did not report the expected player version after startup.");
            }
            TryDelete(backup);
        }
        catch
        {
            if (next is not null) Stop(next);
            if (File.Exists(backup))
            {
                if (File.Exists(launch.Executable)) File.Replace(backup, launch.Executable, null);
                else File.Move(backup, launch.Executable);
            }

            using var previous = Start(launch.Executable, launch.WorkingDirectory, launch.Arguments);
            throw;
        }
        finally
        {
            next?.Dispose();
        }
    }

    private static async Task<bool> WaitForMarker(string path, Process writer, TimeSpan timeout, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        while (!writer.HasExited && Stopwatch.GetElapsedTime(start) < timeout)
        {
            if (File.Exists(path)) return true;
            await Task.Delay(100, token);
        }
        return false;
    }

    private static Process Start(string executable, string workingDirectory, string[] arguments, Guid? token = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (token is { } id) start.Environment[ReadyVariable] = id.ToString("N");
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new IOException("The portable player process did not start.");
    }

    private static void Stop(Process process)
    {
        if (process.HasExited) return;
        try
        {
            process.Kill();
        }
        catch (InvalidOperationException) when (process.HasExited) { }
        if (!process.WaitForExit(5000)) throw new IOException("The replacement process did not stop for rollback.");
    }

    private static void WriteResult(string directory, string message)
    {
        try { File.WriteAllText(Path.Combine(directory, "portable-update-result.txt"), message); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool IsAgentPath(string path) =>
        Path.IsPathFullyQualified(path) && string.Equals(Path.GetFileName(path), AgentName, StringComparison.OrdinalIgnoreCase);
    private static bool SamePath(string? left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    private static string StagedPath(UpdatePlan plan) => plan.Launch.Executable + $".{plan.Token:N}.new";
    private static string PreparedPath(string directory, Guid token) => Path.Combine(directory, $"portable-prepared-{token:N}");
    private static string ReadyPath(string directory, Guid token) => Path.Combine(directory, $"portable-ready-{token:N}");

    private sealed record UpdatePlan(PortableLaunch Launch, int ParentId, DateTime ParentStartedAt, Guid Token, UpdateManifest Manifest);
}

internal sealed record PortableLaunch(string Executable, string WorkingDirectory, string[] Arguments);
