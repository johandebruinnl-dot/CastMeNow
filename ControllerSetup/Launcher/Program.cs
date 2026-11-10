using System.Text.Json;
using Microsoft.Win32;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            return OpenControllerAsync(args).GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            WindowsApp.ShowError(error);
            return 1;
        }
    }

    private static async Task<int> OpenControllerAsync(string[] args)
    {
        var editorUrl = ReadInstalledEditorUrl();
        var startWorker = args is ["--start-service"];
        if (args.Length != 0 && !startWorker)
        {
            throw new ArgumentException("The launcher received an unknown option.");
        }

        if (startWorker)
        {
            WindowsApp.RequireAdministrator();
            await StartServiceAsync();
            return 0;
        }

        if (!await ControllerIsReadyAsync(editorUrl))
        {
            if (WindowsApp.IsAdministrator())
            {
                editorUrl = await StartServiceAsync();
            }
            else if (await WindowsApp.RunElevatedAsync(["--start-service"]) is not 0)
            {
                return 1;
            }
        }

        WindowsApp.Open(editorUrl.AbsoluteUri);
        return 0;
    }

    private static Uri ReadInstalledEditorUrl()
    {
        var settings = Path.Combine(FindInstalledRelease().FullName, "launcher-settings.json");
        if (!File.Exists(settings))
        {
            throw new InvalidOperationException("Install Cast Me Now with CastMeNow.Setup.exe, then open Cast Me Now from Start.");
        }

        using var json = JsonDocument.Parse(File.ReadAllText(settings));
        return WindowsApp.ReadEditorUrl(json.RootElement.GetProperty("editorUrl").GetString());
    }

    private static Task<Uri> StartServiceAsync()
    {
        var script = new FileInfo(Path.Combine(FindInstalledRelease().FullName, "Install-ControllerService.ps1"));
        if (!script.Exists || (script.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("Run CastMeNow.Setup.exe to repair the installed controller.");
        }
        return WindowsApp.RunServiceScriptAsync(script.FullName, ["-StartOnly"]);
    }

    private static DirectoryInfo FindInstalledRelease()
    {
        using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\CastMeNow");
        var imagePath = service?.GetValue("ImagePath") as string;
        if (imagePath is null || imagePath.Length < 3 || imagePath[0] != '"' || imagePath[^1] != '"')
        {
            throw new InvalidOperationException("Install Cast Me Now with CastMeNow.Setup.exe.");
        }

        var image = new FileInfo(imagePath[1..^1]);
        var release = image.Directory!;
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var appRoot = new DirectoryInfo(Path.Combine(programFiles, "Cast Me Now"));
        var controllerRoot = new DirectoryInfo(Path.Combine(appRoot.FullName, "Controller"));
        if (!image.Name.Equals("CastMeNow.exe", StringComparison.OrdinalIgnoreCase)
            || !Guid.TryParseExact(release.Name, "N", out _)
            || !string.Equals(release.Parent?.FullName, controllerRoot.FullName, StringComparison.OrdinalIgnoreCase)
            || !IsRegularDirectory(release) || !IsRegularDirectory(controllerRoot) || !IsRegularDirectory(appRoot))
        {
            throw new InvalidOperationException("The installed controller was not found in Program Files. Run CastMeNow.Setup.exe to repair it.");
        }
        return release;
    }

    private static bool IsRegularDirectory(DirectoryInfo directory) =>
        directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) == 0;

    private static async Task<bool> ControllerIsReadyAsync(Uri editorUrl)
    {
        using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
        using var http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(2),
            MaxResponseContentBufferSize = 4096
        };
        try
        {
            using var response = await http.GetAsync(new Uri(editorUrl, "/api/controller/service"));
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            using var status = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return status.RootElement.ValueKind == JsonValueKind.Object
                && status.RootElement.TryGetProperty("canShutDown", out var available)
                && available.ValueKind == JsonValueKind.True;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
        {
            return false;
        }
    }
}
