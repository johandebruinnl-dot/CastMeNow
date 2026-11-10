using CastMeNow;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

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
            if (args.Length is 3 or 5 && args[0] == "--install")
            {
                InstallAsync(args[1], args[2], args.ElementAtOrDefault(3), args.ElementAtOrDefault(4))
                    .GetAwaiter().GetResult();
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
            if (string.Equals(requestFile, logPath, StringComparison.OrdinalIgnoreCase))
                logPath = requestFile + ".log";
            using var request = JsonDocument.Parse(await File.ReadAllTextAsync(requestFile));
            string? ReadOption(string name) => request.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
            await File.WriteAllTextAsync(logPath, "Installing the controller service." + Environment.NewLine);
            var editor = await InstallAsync(ReadOption("dataDirectory"), ReadOption("listenUrls"),
                ReadOption("controllerAddress"), ReadOption("defaultLanguage"));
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

    internal static Task<Uri> InstallAsync(string? dataDirectory, string? listenUrls,
        string? controllerAddress, string? defaultLanguage) => Task.Run(() =>
    {
        WindowsApp.RequireAdministrator();
        defaultLanguage = defaultLanguage?.Trim().ToLowerInvariant();
        if (defaultLanguage is not (null or "" or "en" or "nl"))
        {
            throw new ArgumentException("Select English or Nederlands for the default language.");
        }
        // Validate before taking the existing service offline. Apply the selected port once known.
        ControllerAddress.Normalize(controllerAddress, Uri.UriSchemeHttp, null);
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
            return WindowsControllerService.Install(staging.FullName, dataDirectory, listenUrls,
                (directory, editor) => SaveSettings(directory,
                    ControllerAddress.Normalize(controllerAddress, editor.Scheme, editor.Port), defaultLanguage));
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
    });

    private static Action? SaveSettings(string directory, string? address, string? language)
    {
        if (address is null && string.IsNullOrEmpty(language)) return null;

        var path = Path.Combine(directory, "controller-settings.json");
        byte[]? previous = null;
        if (File.Exists(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("The controller settings file must not be a symbolic link.");
            }
            previous = File.ReadAllBytes(path);
        }

        var settings = previous is null ? new JsonObject() : JsonNode.Parse(previous) as JsonObject
            ?? throw new InvalidDataException("The controller settings file is invalid.");
        if (address is not null) settings["address"] = address;
        if (!string.IsNullOrEmpty(language)) settings["defaultLanguage"] = language;

        ReplaceSettings(path, JsonSerializer.SerializeToUtf8Bytes(settings));
        return () =>
        {
            if (previous is null) File.Delete(path);
            else ReplaceSettings(path, previous);
        };
    }

    private static void ReplaceSettings(string path, byte[] data)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(data);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
