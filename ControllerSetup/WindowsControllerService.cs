using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

internal static class WindowsControllerService
{
    private const string ServiceName = "CastMeNow";
    private const string ServiceAccount = @"NT SERVICE\CastMeNow";
    private const string ControllerExe = "CastMeNow.exe";
    private const string LauncherExe = "CastMeNow.Launcher.exe";
    private const string PauseMarker = "controller-paused";
    private const uint ReadService = 0x0001 | 0x0004;
    private const uint StartStopService = ReadService | 0x0010 | 0x0020;
    private const uint ManageService = StartStopService | 0x0002 | 0x10000;
    private const uint NoChange = uint.MaxValue;
    private const uint Automatic = 2;
    private const uint Manual = 3;
    private const uint Disabled = 4;
    private const uint OwnProcess = 0x10;
    private const uint Stopped = 1;
    private const uint StartPending = 2;
    private const uint StopPending = 3;
    private const uint Running = 4;
    private const int InsufficientBuffer = 122;
    private const int ServiceMissing = 1060;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(2),
        MaxResponseContentBufferSize = 4096
    };

#if !CASTMENOW_LAUNCHER
    internal static Uri Install(string packagePath, string? dataDirectory, string? listenUrls,
        Func<string, Uri, Action?>? configure = null)
    {
        WindowsApp.RequireAdministrator();
        return WithInstallLock(() =>
        {
            using var manager = OpenManager(0x0001 | 0x0002);
            using var previous = OpenController(manager, ManageService, allowMissing: true);
            var previousConfig = previous is null ? null : ReadConfig(previous);
            var previousRelease = previousConfig is null ? null : InstalledRelease(previousConfig);
            if (previousConfig?.StartType == Disabled)
                throw new InvalidOperationException("Enable the Cast Me Now Controller service in Windows Services before upgrading.");

            var settings = previousRelease is null ? new JsonObject() : ReadSettings(previousRelease);
            var previousData = Setting(settings, "CASTMENOW_DATA_DIR");
            var data = DataPath(Choose(dataDirectory, previousData,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Cast Me Now", "Data")));
            var listeners = ParseListeners(Choose(listenUrls, Setting(settings, "urls"), "http://127.0.0.1:5080"));
            var package = new DirectoryInfo(packagePath);
            EnsureRegularDirectories(package);
            if (PathsOverlap(package.FullName, InstallRoot) || PathsOverlap(package.FullName, data))
                throw new ArgumentException("Choose a dedicated controller package folder outside the installation and data folders.");
            foreach (var name in new[] { ControllerExe, LauncherExe, "coreclr.dll", Path.Combine("wwwroot", "index.html") })
            {
                if (!IsRegularFile(Path.Combine(package.FullName, name)))
                    throw new ArgumentException("The installer does not contain a complete controller package.");
            }

            var release = new DirectoryInfo(Path.Combine(InstallRoot, Guid.NewGuid().ToString("N")));
            var pauseFile = Path.Combine(data, PauseMarker);
            var wasRunning = previous is not null && ReadStatus(previous).CurrentState is Running or StartPending;
            var madeRelease = false;
            var canRemoveRelease = true;
            ServiceHandle? created = null;
            Action? undoConfiguration = null;
            Action? undoPermissions = null;
            Action? undoEventSource = null;
            byte[]? pauseContents = null;
            try
            {
                EnsureRegularDirectories(release, allowMissing: true);
                if (release.Exists) throw new IOException("The generated controller release folder is already in use.");
                release.Create();
                madeRelease = true;
                CopyPackage(package, release, topLevel: true);
                settings["CASTMENOW_DATA_DIR"] = data;
                settings["CASTMENOW_MANAGED_SHUTDOWN"] = true;
                settings["urls"] = listeners.Bindings;
                File.WriteAllText(Path.Combine(release.FullName, "appsettings.json"),
                    settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

                var binary = $"\"{Path.Combine(release.FullName, ControllerExe)}\"";
                if (previous is not null)
                {
                    Stop(previous);
                    ChangeConfig(previous, binaryPath: binary);
                }
                else
                {
                    created = CreateServiceW(manager, ServiceName, "Cast Me Now Controller", ManageService, OwnProcess,
                        Manual, 1, binary, null, IntPtr.Zero, null, ServiceAccount, null);
                    if (created.IsInvalid) throw Win32("Registering the Cast Me Now Controller service");
                }
                canRemoveRelease = false;
                var service = previous ?? created!;
                Directory.CreateDirectory(data);
                EnsureRegularDirectories(new DirectoryInfo(data));
                undoPermissions = GrantDataAccess(new DirectoryInfo(data));
                undoEventSource = RegisterEventSource(release);
                undoConfiguration = configure?.Invoke(data, listeners.Editor);
                pauseContents = ClearPause(pauseFile);
                StartAndWait(service, listeners.Editor);
                ChangeConfig(service, startType: Automatic);
                CreateShortcut(release);
                ConfigureRecovery(service);
                return listeners.Editor;
            }
            catch (Exception failure)
            {
                var errors = new List<Exception>();
                var service = previous ?? created;
                if (!canRemoveRelease && service is not null && Undo(() => Stop(service), errors))
                {
                    if (pauseContents is not null) Undo(() => RestorePause(pauseFile, pauseContents), errors);
                    if (undoConfiguration is not null) Undo(undoConfiguration, errors);
                    if (undoPermissions is not null) Undo(undoPermissions, errors);
                    if (undoEventSource is not null) Undo(undoEventSource, errors);
                    canRemoveRelease = previousConfig is not null
                        ? Undo(() => ChangeConfig(service, previousConfig.BinaryPath, previousConfig.StartType), errors)
                        : Undo(() => Check(DeleteService(service), "Removing the failed controller service"), errors);
                }
                if (canRemoveRelease && wasRunning && previous is not null
                    && (previousData is null || !File.Exists(Path.Combine(previousData, PauseMarker))))
                {
                    Undo(() => Start(previous), errors);
                }
                if (errors.Count != 0)
                {
                    var details = string.Join(" ", errors.Select(error => error.Message));
                    throw new InvalidOperationException($"{failure.Message} The previous service state could not be fully restored. {details}",
                        new AggregateException([failure, .. errors]));
                }
                throw;
            }
            finally
            {
                created?.Dispose();
                if (madeRelease && canRemoveRelease && release.Exists)
                {
                    try
                    {
                        EnsureRegularDirectories(release);
                        if (string.Equals(release.Parent?.FullName, InstallRoot, StringComparison.OrdinalIgnoreCase))
                            release.Delete(recursive: true);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        });
    }
#endif

    internal static Uri ReadInstalledEditorUrl()
    {
        using var manager = OpenManager(0x0001);
        using var service = OpenController(manager, ReadService)!;
        var settings = ReadSettings(InstalledRelease(ReadConfig(service)));
        return ParseListeners(Setting(settings, "urls") ?? "").Editor;
    }

    internal static bool IsReady(Uri editor)
    {
        using var manager = OpenManager(0x0001);
        using var service = OpenController(manager, 0x0004, allowMissing: true);
        return service is not null && IsReady(service, editor);
    }

    internal static Uri Resume()
    {
        WindowsApp.RequireAdministrator();
        return WithInstallLock(() =>
        {
            using var manager = OpenManager(0x0001);
            using var service = OpenController(manager, StartStopService)!;
            var config = ReadConfig(service);
            var settings = ReadSettings(InstalledRelease(config));
            if (config.StartType == Disabled)
                throw new InvalidOperationException("Enable the Cast Me Now Controller service in Windows Services before starting it.");
            var editor = ParseListeners(Setting(settings, "urls") ?? "").Editor;
            var data = DataPath(Setting(settings, "CASTMENOW_DATA_DIR") ?? "");
            EnsureRegularDirectories(new DirectoryInfo(data));
            var pauseFile = Path.Combine(data, PauseMarker);
            byte[]? pauseContents = null;
            try
            {
                if (File.Exists(pauseFile))
                {
                    Stop(service);
                    pauseContents = ClearPause(pauseFile);
                }
                StartAndWait(service, editor);
                return editor;
            }
            catch (Exception failure)
            {
                if (pauseContents is not null)
                {
                    var errors = new List<Exception>();
                    Undo(() => RestorePause(pauseFile, pauseContents), errors);
                    Undo(() => Stop(service), errors);
                    if (errors.Count != 0)
                        throw new InvalidOperationException($"{failure.Message} The previous shutdown state could not be fully restored.",
                            new AggregateException([failure, .. errors]));
                }
                throw;
            }
        });
    }

    private static string InstallRoot
    {
        get
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!Path.IsPathFullyQualified(programFiles))
                throw new InvalidOperationException("Setup could not locate Windows Program Files.");
            return Path.Combine(programFiles, "Cast Me Now", "Controller");
        }
    }

    private static T WithInstallLock<T>(Func<T> operation)
    {
        using var mutex = new Mutex(false, @"Global\CastMeNow-ControllerInstall");
        bool locked;
        try { locked = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { locked = true; }
        if (!locked) throw new InvalidOperationException("Another Cast Me Now installation or startup is in progress.");
        try { return operation(); }
        finally { mutex.ReleaseMutex(); }
    }

    private static DirectoryInfo InstalledRelease(ServiceConfiguration config)
    {
        if (config.ServiceType != OwnProcess || !string.Equals(config.Account, ServiceAccount, StringComparison.OrdinalIgnoreCase)
            || config.BinaryPath.Length < 3 || config.BinaryPath[0] != '"' || config.BinaryPath[^1] != '"'
            || config.BinaryPath.AsSpan(1, config.BinaryPath.Length - 2).Contains('"'))
        {
            throw new InvalidOperationException("The CastMeNow service name is already in use by a different installation.");
        }
        var exe = new FileInfo(config.BinaryPath[1..^1]);
        var release = exe.Directory!;
        if (!string.Equals(exe.Name, ControllerExe, StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(release.Name, "N", out _)
            || !string.Equals(release.Parent?.FullName, InstallRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The installed controller is outside the expected Program Files folder.");
        }
        EnsureRegularDirectories(release);
        if (exe.Exists && !IsRegularFile(exe.FullName))
            throw new InvalidOperationException("The installed controller executable is not a regular file.");
        return release;
    }

    private static JsonObject ReadSettings(DirectoryInfo release)
    {
        var path = Path.Combine(release.FullName, "appsettings.json");
        if (!IsRegularFile(path)) throw new InvalidOperationException("Run CastMeNow.Setup.exe to repair the installed controller.");
        return JsonNode.Parse(File.ReadAllText(path), new JsonNodeOptions { PropertyNameCaseInsensitive = true }) as JsonObject
            ?? throw new InvalidOperationException("The installed controller settings are invalid.");
    }

    private static string? Setting(JsonObject settings, string name) => settings[name]?.GetValue<string>();

    private static string Choose(string? requested, string? existing, string fallback) =>
        !string.IsNullOrWhiteSpace(requested) ? requested : !string.IsNullOrWhiteSpace(existing) ? existing : fallback;

    private static (string Bindings, Uri Editor) ParseListeners(string value)
    {
        Uri? editor = null;
        var bindings = new List<string>();
        foreach (var binding in value.Split(';'))
        {
            if (!Uri.TryCreate(binding.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp
                || uri.PathAndQuery != "/" || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0 || uri.Port == 0
                || (!uri.IsLoopback && uri.HostNameType is not (UriHostNameType.IPv4 or UriHostNameType.IPv6)))
            {
                throw new ArgumentException("Use HTTP listener origins with local IP addresses or localhost, separated by semicolons.");
            }
            if (editor is null)
            {
                if (uri.IsLoopback) editor = uri;
                else if (uri.Host == "0.0.0.0") editor = new UriBuilder(Uri.UriSchemeHttp, "127.0.0.1", uri.Port).Uri;
            }
            bindings.Add(uri.GetLeftPart(UriPartial.Authority));
        }
        return (string.Join(';', bindings), editor ?? throw new ArgumentException("Include a loopback listener or 0.0.0.0 for the editor."));
    }

    private static string DataPath(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("Choose a folder on a local drive outside the controller installation folder.");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var root = Path.GetPathRoot(full);
        if (root is not { Length: 3 } || !char.IsAsciiLetter(root[0]) || root[1] != ':' || full == root
            || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable) || PathsOverlap(full, InstallRoot))
        {
            throw new ArgumentException("Choose a folder on a local drive outside the controller installation folder.");
        }
        EnsureRegularDirectories(new DirectoryInfo(full), allowMissing: true);
        return full;
    }

    private static bool PathsOverlap(string first, string second) =>
        ContainsPath(first, second) || ContainsPath(second, first);

    private static bool ContainsPath(string root, string path) =>
        string.Equals(root, path, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void EnsureRegularDirectories(DirectoryInfo directory, bool allowMissing = false)
    {
        for (DirectoryInfo? current = directory; current is not null; current = current.Parent)
        {
            try
            {
                var attributes = File.GetAttributes(current.FullName);
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new IOException($"Choose a regular folder. {current.FullName} is a file or link.");
            }
            catch (FileNotFoundException) when (allowMissing) { }
            catch (DirectoryNotFoundException) when (allowMissing) { }
        }
    }

    private static bool IsRegularFile(string path) =>
        File.Exists(path) && (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;

    private static void CopyPackage(DirectoryInfo source, DirectoryInfo destination, bool topLevel = false)
    {
        foreach (var entry in source.EnumerateFileSystemInfos())
        {
            if (topLevel && (entry.Name.Equals("App_Data", StringComparison.OrdinalIgnoreCase)
                || entry.Name.Equals("Install-ControllerService.ps1", StringComparison.OrdinalIgnoreCase)
                || entry.Name.Equals("launcher-settings.json", StringComparison.OrdinalIgnoreCase))) continue;
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The controller package contains a file or folder link.");
            if (entry is DirectoryInfo folder) CopyPackage(folder, destination.CreateSubdirectory(entry.Name));
            else File.Copy(entry.FullName, Path.Combine(destination.FullName, entry.Name));
        }
    }

    private static Action GrantDataAccess(DirectoryInfo data)
    {
        var permissions = data.GetAccessControl(AccessControlSections.Access);
        var original = permissions.GetSecurityDescriptorBinaryForm();
        var account = (SecurityIdentifier)new NTAccount(ServiceAccount).Translate(typeof(SecurityIdentifier));
        permissions.SetAccessRule(new FileSystemAccessRule(account, FileSystemRights.Modify,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        data.SetAccessControl(permissions);
        return () =>
        {
            var restored = new DirectorySecurity();
            restored.SetSecurityDescriptorBinaryForm(original, AccessControlSections.Access);
            data.SetAccessControl(restored);
        };
    }

    private static Action? RegisterEventSource(DirectoryInfo release)
    {
        const string logKey = @"SYSTEM\CurrentControlSet\Services\EventLog\Application";
        using var log = Registry.LocalMachine.OpenSubKey(logKey, writable: true)
            ?? throw new InvalidOperationException("The Windows Application event log is unavailable.");
        using var existing = log.OpenSubKey(ServiceName);
        if (existing is not null) return null;
        var messages = Path.Combine(release.FullName, "System.Diagnostics.EventLog.Messages.dll");
        if (!IsRegularFile(messages))
            throw new IOException("The controller package is missing its Windows Event Log message file.");
        using var source = log.CreateSubKey(ServiceName);
        try { source.SetValue("EventMessageFile", messages, RegistryValueKind.ExpandString); }
        catch
        {
            source.Dispose();
            log.DeleteSubKey(ServiceName, throwOnMissingSubKey: false);
            throw;
        }
        return () =>
        {
            using var application = Registry.LocalMachine.OpenSubKey(logKey, writable: true);
            application?.DeleteSubKey(ServiceName, throwOnMissingSubKey: false);
        };
    }

    private static byte[]? ClearPause(string path)
    {
        if (!File.Exists(path)) return null;
        if (!IsRegularFile(path)) throw new IOException("The controller shutdown marker is not a regular file.");
        byte[] contents;
        using (var file = File.OpenRead(path))
        {
            if (file.Length > 1024) throw new IOException("The controller shutdown marker is invalid.");
            contents = new byte[file.Length];
            file.ReadExactly(contents);
        }
        File.Delete(path);
        return contents;
    }

    private static void RestorePause(string path, byte[] contents)
    {
        if (IsRegularFile(path)) return;
        using var marker = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        marker.Write(contents);
        marker.Flush(flushToDisk: true);
    }

#if !CASTMENOW_LAUNCHER
    private static void CreateShortcut(DirectoryInfo release)
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        var temporary = Path.Combine(programs, $"CastMeNow-{Guid.NewGuid():N}.lnk");
        try
        {
            WriteShortcut(temporary, Path.Combine(release.FullName, LauncherExe), release.FullName);
            File.Move(temporary, Path.Combine(programs, "Cast Me Now.lnk"), overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        try { File.Delete(Path.Combine(programs, "Open Cast Me Now.url")); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void WriteShortcut(string path, string target, string directory)
    {
        var shortcut = (IShellLinkW)new ShellLink();
        try
        {
            shortcut.SetPath(target);
            shortcut.SetWorkingDirectory(directory);
            shortcut.SetDescription("Start Cast Me Now and open the controller editor");
            ((IPersistFile)shortcut).Save(path, false);
        }
        finally { Marshal.FinalReleaseComObject(shortcut); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        // Declaration order is the Shell Link COM vtable order.
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder description, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out ushort hotkey);
        void SetHotkey(ushort hotkey);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder icon, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string icon, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr owner, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
#endif

    private static bool Undo(Action action, List<Exception> errors)
    {
        try { action(); return true; }
        catch (Exception error) { errors.Add(error); return false; }
    }

    private static void StartAndWait(ServiceHandle service, Uri editor)
    {
        Start(service);
        var clock = Stopwatch.StartNew();
        do
        {
            if (IsReady(service, editor)) return;
            Thread.Sleep(300);
        } while (clock.Elapsed < Timeout);
        throw new InvalidOperationException("The controller service did not serve the local editor. Check the Windows Application event log.");
    }

    private static void Start(ServiceHandle service)
    {
        var clock = Stopwatch.StartNew();
        uint state;
        while ((state = ReadStatus(service).CurrentState) == StopPending && clock.Elapsed < Timeout)
            Thread.Sleep(200);
        if (state is Running or StartPending) return;
        if (!StartServiceW(service, 0, IntPtr.Zero) && Marshal.GetLastPInvokeError() != 1056)
            throw Win32("Starting the controller service");
    }

    private static void Stop(ServiceHandle service)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            var state = ReadStatus(service).CurrentState;
            if (state == Stopped) return;
            if (state is not (StopPending or StartPending) && !ControlService(service, 1, out _)
                && Marshal.GetLastPInvokeError() is not (1061 or 1062))
            {
                throw Win32("Stopping the controller service");
            }
            Thread.Sleep(200);
        } while (clock.Elapsed < Timeout);
        throw new TimeoutException("The controller service did not stop.");
    }

    private static bool IsReady(ServiceHandle service, Uri editor)
    {
        var status = ReadStatus(service);
        if (status.CurrentState != Running || status.ProcessId == 0
            || !(OwnsListener(status.ProcessId, editor.Port, 2) || OwnsListener(status.ProcessId, editor.Port, 23)))
            return false;
        try
        {
            using var response = Http.GetAsync(new Uri(editor, "/api/controller/service")).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode) return false;
            using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("canShutDown", out var ready) && ready.ValueKind == JsonValueKind.True;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
        {
            return false;
        }
    }

    private static bool OwnsListener(uint processId, int port, uint family)
    {
        uint bytes = 0;
        const int ownerPidListener = 3;
        if (GetExtendedTcpTable(null, ref bytes, false, family, ownerPidListener, 0) != InsufficientBuffer) return false;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var table = new byte[bytes];
            var result = GetExtendedTcpTable(table, ref bytes, false, family, ownerPidListener, 0);
            if (result == InsufficientBuffer) continue;
            if (result != 0 || bytes < 4) return false;
            var count = BinaryPrimitives.ReadUInt32LittleEndian(table);
            var rowSize = family == 2 ? 24 : 56;
            var portOffset = family == 2 ? 8 : 20;
            for (var row = 0; row < count && 4 + (row + 1) * rowSize <= bytes; row++)
            {
                var offset = 4 + row * rowSize;
                if (BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(offset + rowSize - 4, 4)) == processId
                    && BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(offset + portOffset, 2)) == port)
                    return true;
            }
            return false;
        }
        return false;
    }

    private static ServiceHandle OpenManager(uint access)
    {
        var manager = OpenSCManagerW(null, null, access);
        if (manager.IsInvalid) throw Win32("Opening the Windows Service Control Manager");
        return manager;
    }

    private static ServiceHandle? OpenController(ServiceHandle manager, uint access, bool allowMissing = false)
    {
        var service = OpenServiceW(manager, ServiceName, access);
        if (!service.IsInvalid) return service;
        if (Marshal.GetLastPInvokeError() != ServiceMissing) throw Win32("Opening the controller service");
        service.Dispose();
        if (allowMissing) return null;
        throw new InvalidOperationException("Install Cast Me Now with CastMeNow.Setup.exe.");
    }

    private static ServiceConfiguration ReadConfig(ServiceHandle service)
    {
        if (QueryServiceConfigW(service, IntPtr.Zero, 0, out var size) || Marshal.GetLastPInvokeError() != InsufficientBuffer)
            throw Win32("Reading the controller service configuration");
        var buffer = Marshal.AllocHGlobal(checked((int)size));
        try
        {
            Check(QueryServiceConfigW(service, buffer, size, out _), "Reading the controller service configuration");
            var config = Marshal.PtrToStructure<NativeConfiguration>(buffer);
            return new ServiceConfiguration(config.Type, config.StartType, Marshal.PtrToStringUni(config.BinaryPath) ?? "",
                Marshal.PtrToStringUni(config.Account) ?? "");
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static NativeStatus ReadStatus(ServiceHandle service)
    {
        Check(QueryServiceStatusEx(service, 0, out var status, (uint)Marshal.SizeOf<NativeStatus>(), out _),
            "Reading the controller service status");
        return status;
    }

    private static void ChangeConfig(ServiceHandle service, string? binaryPath = null, uint startType = NoChange) =>
        Check(ChangeServiceConfigW(service, NoChange, startType, NoChange, binaryPath, null, IntPtr.Zero, null, null, null, null),
            "Updating the controller service configuration");

    private static void ConfigureRecovery(ServiceHandle service)
    {
        var actions = Marshal.AllocHGlobal(3 * 8);
        try
        {
            for (var index = 0; index < 3; index++) Marshal.WriteInt32(actions, index * 8, 1);
            Marshal.WriteInt32(actions, 4, 10_000);
            Marshal.WriteInt32(actions, 12, 30_000);
            Marshal.WriteInt32(actions, 20, 60_000);
            var recovery = new NativeFailureActions { ResetSeconds = 86_400, Count = 3, Actions = actions };
            if (!ChangeServiceConfig2W(service, 2, in recovery))
                Trace.TraceWarning(Win32("Setting the controller service recovery policy").Message);
        }
        finally { Marshal.FreeHGlobal(actions); }
    }

    private static void Check(bool succeeded, string operation)
    {
        if (!succeeded) throw Win32(operation);
    }

    private static Win32Exception Win32(string operation)
    {
        var code = Marshal.GetLastPInvokeError();
        return new Win32Exception(code, $"{operation} failed. {new Win32Exception(code).Message} ({code})");
    }

    private sealed record ServiceConfiguration(uint ServiceType, uint StartType, string BinaryPath, string Account);

    private sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ServiceHandle() : base(ownsHandle: true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeConfiguration
    {
        public uint Type, StartType, ErrorControl;
        public IntPtr BinaryPath, LoadOrderGroup;
        public uint TagId;
        public IntPtr Dependencies, Account, DisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeStatus
    {
        public uint Type, CurrentState, ControlsAccepted, Win32ExitCode, ServiceExitCode, CheckPoint, WaitHint, ProcessId, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ControlStatus
    {
        public uint Type, CurrentState, ControlsAccepted, Win32ExitCode, ServiceExitCode, CheckPoint, WaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFailureActions
    {
        public uint ResetSeconds;
        public IntPtr RebootMessage, Command;
        public uint Count;
        public IntPtr Actions;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern ServiceHandle OpenSCManagerW(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern ServiceHandle OpenServiceW(ServiceHandle manager, string service, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern ServiceHandle CreateServiceW(ServiceHandle manager, string name, string displayName,
        uint access, uint type, uint startType, uint errorControl, string binaryPath, string? loadOrder,
        IntPtr tag, string? dependencies, string account, string? password);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(ServiceHandle service, uint type, uint startType, uint errorControl,
        string? binaryPath, string? loadOrder, IntPtr tag, string? dependencies, string? account, string? password, string? displayName);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2W(ServiceHandle service, uint level, in NativeFailureActions information);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfigW(ServiceHandle service, IntPtr buffer, uint size, out uint required);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(ServiceHandle service, int informationLevel,
        out NativeStatus status, uint size, out uint required);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(ServiceHandle service, uint control, out ControlStatus status);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceW(ServiceHandle service, uint argumentCount, IntPtr arguments);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteService(ServiceHandle service);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr service);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetExtendedTcpTable([Out] byte[]? table, ref uint bytes,
        [MarshalAs(UnmanagedType.Bool)] bool sorted, uint family, int tableClass, uint reserved);
}
