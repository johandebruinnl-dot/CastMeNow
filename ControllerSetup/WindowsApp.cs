using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

internal static class WindowsApp
{
    private const int ErrorCancelled = 1223;
    private const string EditorUrlPrefix = "CASTMENOW_EDITOR_URL=";
    private const string AppTitle = "Cast Me Now";

    internal static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static void RequireAdministrator()
    {
        if (!IsAdministrator())
        {
            throw new InvalidOperationException("Administrator approval is required to install or start the controller.");
        }
    }

    internal static async Task<int?> RunElevatedAsync(IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows could not start the app.");
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == ErrorCancelled)
        {
            return null;
        }
    }

    internal static async Task<Uri> RunServiceScriptAsync(string script, IEnumerable<string> arguments)
    {
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powershell)
        {
            WorkingDirectory = Path.GetDirectoryName(script)!,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script })
        {
            start.ArgumentList.Add(argument);
        }
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows PowerShell could not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stdout = await output;
        var stderr = await errors;
        if (process.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            if (string.IsNullOrWhiteSpace(details))
            {
                details = $"Windows PowerShell exited with code {process.ExitCode}.";
            }
            throw new InvalidOperationException(details.Trim());
        }

        var result = stdout.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(line => line.StartsWith(EditorUrlPrefix, StringComparison.Ordinal));
        return result is null
            ? throw new InvalidOperationException("Setup did not receive the controller address from Windows.")
            : ReadEditorUrl(result[EditorUrlPrefix.Length..]);
    }

    internal static Uri ReadEditorUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp
            || !uri.IsLoopback || uri.PathAndQuery != "/" || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
        {
            throw new InvalidOperationException("The installed app's local controller address is invalid.");
        }
        return uri;
    }

    internal static void Open(string target)
    {
        using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    internal static void ShowError(Exception error)
    {
        var message = error.Message;
        if (message.Length > 1800)
        {
            message = message[..1800] + "\n…";
        }
        MessageBox(IntPtr.Zero, message, AppTitle, 0x10);
    }

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBox(IntPtr window, string text, string caption, uint type);
}
