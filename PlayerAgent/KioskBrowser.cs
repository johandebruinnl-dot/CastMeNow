using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

internal static class KioskBrowser
{
    public static void Start(string address, string dataDirectory, string? configuredBrowser)
    {
        var browser = configuredBrowser ?? DefaultBrowser();
        if (browser is null)
        {
            Console.Error.WriteLine("A kiosk browser was not found. Open the player URL in your browser or set --browser to an executable path.");
            return;
        }

        var startInfo = new ProcessStartInfo(browser) { UseShellExecute = false };
        startInfo.ArgumentList.Add($"--user-data-dir={ProfileDirectory(dataDirectory)}");
        startInfo.ArgumentList.Add("--no-first-run");
        startInfo.ArgumentList.Add("--kiosk");
        startInfo.ArgumentList.Add(address);
        if (OperatingSystem.IsWindows() && Path.GetFileNameWithoutExtension(browser).Equals("msedge", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add("--edge-kiosk-type=fullscreen");
        }

        try
        {
            using var process = Process.Start(startInfo);
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            Console.Error.WriteLine($"Could not open the kiosk browser. Open the player URL manually. {error.Message}");
        }
    }

    private static string ProfileDirectory(string dataDirectory)
    {
        if (OperatingSystem.IsWindows()) return Path.Combine(dataDirectory, "browser-profile");

        // The Chromium snap can use its own temporary directory even when the agent's data is outside its sandbox.
        var instance = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataDirectory)))[..16];
        return Path.Combine(Path.GetTempPath(), $"castmenow-browser-{instance}");
    }

    private static string? DefaultBrowser()
    {
        if (OperatingSystem.IsWindows())
        {
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };
            return roots.Where(root => !string.IsNullOrEmpty(root))
                .Select(root => Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe"))
                .FirstOrDefault(File.Exists);
        }

        var candidates = new[] { "chromium", "chromium-browser", "google-chrome", "google-chrome-stable" };
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return candidates.SelectMany(name => paths.Select(directory => Path.Combine(directory, name))).FirstOrDefault(File.Exists);
    }
}
