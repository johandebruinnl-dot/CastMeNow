using System.IO.Compression;

internal static class Program
{
    internal static string AppShortcut { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Cast Me Now.lnk");

    [STAThread]
    private static int Main(string[] args)
    {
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
            var arguments = new List<string> { "-LauncherPath", launcher };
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
