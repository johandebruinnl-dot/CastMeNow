using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

internal static class AgentLifecycle
{
    private const string AgentName = "CastMeNow.PlayerAgent.exe";
    private const int ErrorMoreData = 234;
    private const uint TokenQuery = 0x0008;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "validate")
            {
                Uri origin;
                return Uri.TryCreate(args[1], UriKind.Absolute, out origin)
                    && (origin.Scheme == "http" || origin.Scheme == "https")
                    && origin.AbsolutePath == "/" && origin.UserInfo.Length == 0
                    && origin.Query.Length == 0 && origin.Fragment.Length == 0 ? 0 : 1;
            }

            if (args.Length == 1 && args[0] == "start")
            {
#if INSTALLER_TEST
                var testCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CastMeNowInstallerTest", "PlayerAgent");
                Start(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AgentName),
                    "--installed --no-browser --port 18086 --data-dir \"" + testCache + "\"");
#else
                Start(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AgentName), "--installed");
#endif
                return 0;
            }

            Guid transaction;
            if (args.Length != 2 || !Guid.TryParse(args[1], out transaction)) return 1;
            var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
#if INSTALLER_TEST
                "CastMeNowInstallerTest", "PlayerAgent");
#else
                "CastMeNow", "PlayerAgent");
#endif
            var journal = Path.Combine(cache, "installer-" + transaction.ToString("N") + ".resume");
            switch (args[0])
            {
                case "stop":
                    Stop(Path.Combine(cache, "agent.lock"), journal);
                    return 0;
                case "restore":
                    Restore(journal);
                    return 0;
                case "clear":
                    File.Delete(journal);
                    return 0;
                default:
                    return 1;
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static void Stop(string lockPath, string journal)
    {
        if (!Directory.Exists(Path.GetDirectoryName(journal))) return;
        File.Delete(journal);
        if (CanOpenLock(lockPath)) return;

        var owners = GetLockOwners(lockPath);
        if (CanOpenLock(lockPath)) return;
        if (owners.Length != 1) throw new InvalidOperationException("Could not identify the single player holding its cache lock.");

        var owner = owners[0].Process;
        using (var process = Process.GetProcessById(owner.Id))
        using (var current = Process.GetCurrentProcess())
        {
            var expectedStart = ((long)owner.StartTimeHigh << 32) | owner.StartTimeLow;
            if (process.StartTime.ToFileTimeUtc() != expectedStart
                || process.SessionId != current.SessionId || !OwnedByCurrentUser(process))
            {
                throw new InvalidOperationException("The cache belongs to a different player session.");
            }

            var executable = process.MainModule.FileName;
            if (!string.Equals(Path.GetFileName(executable), AgentName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The process holding the cache is not the player agent.");
            }

            var arguments = GetArguments(process.Id);
            File.WriteAllLines(journal, new[] { Encode(executable), Encode(arguments) });
            process.Kill();
            if (!process.WaitForExit(15000) || !CanOpenLock(lockPath))
            {
                throw new InvalidOperationException("The previous player did not release its cache.");
            }
        }
    }

    private static bool CanOpenLock(string path)
    {
        try
        {
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            return true;
        }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (IOException error)
        {
            var code = error.HResult & 0xffff;
            if (code != 32 && code != 33) throw;
            return false;
        }
    }

    private static bool OwnedByCurrentUser(Process process)
    {
        IntPtr token;
        if (!OpenProcessToken(process.Handle, TokenQuery, out token)) return false;
        try
        {
            using (var owner = new WindowsIdentity(token))
            using (var current = WindowsIdentity.GetCurrent())
            {
                return owner.User != null && owner.User.Equals(current.User);
            }
        }
        finally { CloseHandle(token); }
    }

    private static string GetArguments(int id)
    {
        using (var query = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId = " + id))
        using (var results = query.Get())
        {
            var commandLine = results.Cast<ManagementObject>().Select(item => item["CommandLine"] as string).SingleOrDefault();
            if (string.IsNullOrWhiteSpace(commandLine)) throw new InvalidOperationException("Could not record the previous player's launch command.");
            commandLine = commandLine.TrimStart();
            var end = commandLine[0] == '"' ? commandLine.IndexOf('"', 1) + 1 : commandLine.IndexOfAny(new[] { ' ', '\t' });
            if (end < 0) return string.Empty;
            if (end == 0) throw new InvalidOperationException("Could not read the previous player's launch command.");
            return commandLine.Substring(end).TrimStart();
        }
    }

    private static void Restore(string journal)
    {
        if (!File.Exists(journal)) return;
        var lines = File.ReadAllLines(journal);
        try
        {
            if (lines.Length != 2 || !CanOpenLock(Path.Combine(Path.GetDirectoryName(journal), "agent.lock"))) return;
            Start(Decode(lines[0]), Decode(lines[1]));
        }
        finally { File.Delete(journal); }
    }

    private static void Start(string executable, string arguments)
    {
        if (!Path.IsPathRooted(executable) || !File.Exists(executable)
            || !string.Equals(Path.GetFileName(executable), AgentName, StringComparison.OrdinalIgnoreCase)) return;

        using (Process.Start(new ProcessStartInfo(executable, arguments)
        {
            WorkingDirectory = Path.GetDirectoryName(executable),
            UseShellExecute = false,
            CreateNoWindow = true
        })) { }
    }

    private static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value)); }
    private static string Decode(string value) { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }

    private static ProcessInfo[] GetLockOwners(string path)
    {
        uint session;
        if (RmStartSession(out session, 0, new StringBuilder(33)) != 0)
            throw new InvalidOperationException("Could not start Windows Restart Manager.");
        try
        {
            if (RmRegisterResources(session, 1, new[] { path }, 0, IntPtr.Zero, 0, null) != 0)
                throw new InvalidOperationException("Could not inspect the player cache lock.");

            uint needed, count = 0, reasons = 0;
            var code = RmGetList(session, out needed, ref count, null, ref reasons);
            for (var attempt = 0; attempt < 3 && code == ErrorMoreData; attempt++)
            {
                var owners = new ProcessInfo[needed];
                count = needed;
                code = RmGetList(session, out needed, ref count, owners, ref reasons);
                if (code == 0) return owners.Take((int)count).ToArray();
            }
            if (code == 0) return new ProcessInfo[0];
            throw new InvalidOperationException("Could not identify the player cache lock owner.");
        }
        finally { RmEndSession(session); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess
    {
        public int Id;
        public uint StartTimeLow;
        public uint StartTimeHigh;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessInfo
    {
        public UniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
        public uint ApplicationType;
        public uint AppStatus;
        public uint SessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint fileCount, string[] files,
        uint applicationCount, IntPtr applications, uint serviceCount, string[] services);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[] processes, ref uint rebootReasons);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
