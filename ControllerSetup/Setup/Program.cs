using System.IO.Compression;
using System.Text.Json;

internal static class Program
{
    internal static string AppShortcut { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Cast Me Now.lnk");

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--install-unattended", var requestPath])
        {
            return InstallUnattendedAsync(requestPath).GetAwaiter().GetResult();
        }

        try
        {
            if (args is ["--install", var dataDirectory, var listenUrls])
            {
                InstallAsync(dataDirectory, listenUrls).GetAwaiter().GetResult();
                return 0;
            }
            if (args.Length != 0)
            {
                throw new ArgumentException("Setup received an unknown option.");
            }

            ApplicationConfiguration.Initialize();
            Application.Run(new SetupWindow());
            return 0;
        }
        catch (Exception error)
        {
            WindowsApp.ShowError(error);
            return 1;
        }
    }

    private static async Task<int> InstallUnattendedAsync(string requestPath)
    {
        string? logPath = null;
        try
        {
            var requestFile = Path.GetFullPath(requestPath);
            logPath = Path.ChangeExtension(requestFile, ".log");
            await File.WriteAllTextAsync(logPath, "Reading the installation request." + Environment.NewLine);
            using var request = JsonDocument.Parse(await File.ReadAllTextAsync(requestFile));
            var dataDirectory = request.RootElement.TryGetProperty("dataDirectory", out var data) ? data.GetString() : null;
            var listenUrls = request.RootElement.TryGetProperty("listenUrls", out var urls) ? urls.GetString() : null;
            await File.AppendAllTextAsync(logPath, "Installing the controller service." + Environment.NewLine);
            var editor = await InstallAsync(dataDirectory ?? "", listenUrls ?? "");
            await File.AppendAllTextAsync(logPath, "CASTMENOW_EDITOR_URL=" + editor.AbsoluteUri + Environment.NewLine);
            return 0;
        }
        catch (Exception error)
        {
            if (logPath is not null)
            {
                try { await File.AppendAllTextAsync(logPath, error.Message + Environment.NewLine); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return 1;
        }
    }

    internal static async Task<Uri> InstallAsync(string dataDirectory, string listenUrls)
    {
        WindowsApp.RequireAdministrator();
        using var package = typeof(Program).Assembly.GetManifestResourceStream("CastMeNow.ControllerPackage.zip")
            ?? throw new InvalidOperationException("The controller package is missing. Build setup with Publish-ControllerSetup.ps1.");
        using var zip = new ZipArchive(package, ZipArchiveMode.Read);

        // Run the elevated installer only from the protected Program Files directory.
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!Path.IsPathFullyQualified(programFiles))
        {
            throw new InvalidOperationException("Setup could not locate the Windows Program Files folder.");
        }
        var staging = Directory.CreateDirectory(Path.Combine(programFiles, $"CastMeNowSetup-{Guid.NewGuid():N}"));
        try
        {
            zip.ExtractToDirectory(staging.FullName);
            var script = Path.Combine(staging.FullName, "Install-ControllerService.ps1");
            var launcher = Path.Combine(staging.FullName, "CastMeNow.Launcher.exe");
            var arguments = new List<string> { "-PackageDirectory", staging.FullName, "-LauncherPath", launcher };
            if (dataDirectory.Length > 0)
            {
                arguments.AddRange(["-DataDirectory", dataDirectory]);
            }
            if (listenUrls.Length > 0)
            {
                arguments.AddRange(["-ListenUrls", listenUrls]);
            }
            return await WindowsApp.RunServiceScriptAsync(script, arguments);
        }
        finally
        {
            try
            {
                if (string.Equals(staging.Parent?.FullName, programFiles, StringComparison.OrdinalIgnoreCase)
                    && (staging.Attributes & FileAttributes.ReparsePoint) == 0)
                {
                    staging.Delete(recursive: true);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
