using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

internal static class LinuxDisplay
{
    private static readonly Regex CurrentMode = new(
        @"^[ \t]+\S[^\r\n]*\*current[^\r\n]*\r?\n[ \t]+h:[ \t]+width[ \t]+(?<width>\d+)[^\r\n]*\r?\n[ \t]+v:[ \t]+height[ \t]+(?<height>\d+)",
        RegexOptions.Multiline);
    private static readonly Regex EdidProperty = new(@"^[ \t]+EDID:[ \t]*\r?\n(?<rows>(?:[ \t]+[0-9A-Fa-f]{32}[ \t]*\r?\n){8})",
        RegexOptions.Multiline);

    public static async Task<DisplayHardware> Read(CancellationToken cancellationToken)
    {
        // XWayland can report a scaled virtual mode instead of the connector's scanout timing.
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
            && !string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase)
            && await ReadRandR(cancellationToken) is { } report)
        {
            return report;
        }

        const string drm = "/sys/class/drm";
        if (!Directory.Exists(drm)) return DisplayHardware.Unknown;
        try
        {
            var connectors = Directory.EnumerateDirectories(drm, "card*-*")
                .Where(path => ReadSysfsText(path, "status") == "connected" && ReadSysfsText(path, "enabled") == "enabled")
                .Take(2).ToArray();
            if (connectors.Length == 1)
            {
                // DRM sysfs exposes EDID here, but its `modes` file lists supported modes, not the active mode.
                var edid = File.ReadAllBytes(Path.Combine(connectors[0], "edid"));
                return DisplayHardware.FromReport(EdidName(edid), 0, 0);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return DisplayHardware.Unknown;
    }

    private static async Task<DisplayHardware?> ReadRandR(CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("xrandr", "--current --verbose")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.Environment["LC_ALL"] = "C";
        try
        {
            if (!process.Start()) return null;
        }
        catch (Win32Exception) { return null; }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var errors = process.StandardError.ReadToEndAsync(deadline.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(deadline.Token));
            return process.ExitCode == 0 ? ParseRandR(await output) : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
        catch (IOException) { return null; }
        finally
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }
    }

    private static DisplayHardware? ParseRandR(string text)
    {
        var active = Regex.Split(text, @"(?m)(?=^\S)")
            .Where(block => Regex.IsMatch(block, @"^\S+ connected(?: |$)"))
            .Select(block => (Block: block, Mode: CurrentMode.Match(block)))
            .Where(output => output.Mode.Success).ToArray();
        var primary = active.Length == 1 ? active : active.Where(output =>
            Regex.IsMatch(output.Block, @"^\S+ connected primary(?: |$)")).Take(2).ToArray();
        if (primary.Length != 1 || !int.TryParse(primary[0].Mode.Groups["width"].Value, out var width)
            || !int.TryParse(primary[0].Mode.Groups["height"].Value, out var height)) return null;

        var rows = EdidProperty.Match(primary[0].Block).Groups["rows"].Value;
        if (rows.Length == 0) return null;
        var edid = Convert.FromHexString(Regex.Replace(rows, @"\s", ""));
        // A virtual X server can advertise a current mode without a physical connector.
        return ValidEdid(edid) ? DisplayHardware.FromReport(EdidName(edid), width, height) : null;
    }

    private static string? ReadSysfsText(string path, string attribute)
    {
        var file = Path.Combine(path, attribute);
        return File.Exists(file) ? File.ReadAllText(file).Trim() : null;
    }

    private static string? EdidName(byte[] edid)
    {
        if (!ValidEdid(edid)) return null;

        for (var offset = 54; offset <= 108; offset += 18)
        {
            var descriptor = edid.AsSpan(offset, 18);
            if (!descriptor[..5].SequenceEqual(new byte[] { 0, 0, 0, 0xfc, 0 })) continue;

            var name = descriptor[5..];
            var end = name.IndexOfAny((byte)0, (byte)'\n', (byte)'\r');
            if (end >= 0) name = name[..end];
            foreach (var value in name)
            {
                if (value is < 32 or > 126) return null;
            }
            return Encoding.ASCII.GetString(name).Trim();
        }
        return null;
    }

    private static bool ValidEdid(byte[] edid) => edid.Length >= 128
        && edid.AsSpan(0, 8).SequenceEqual(new byte[] { 0, 255, 255, 255, 255, 255, 255, 0 })
        && (edid.Take(128).Sum(value => (int)value) & 255) == 0;
}
