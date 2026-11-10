using Microsoft.Win32;

internal sealed record ScreenSaverSettings(string ControllerUrl, bool Managed)
{
    private const string PolicyKey = @"SOFTWARE\Policies\CastMeNow\ScreenSaver";
    private const string UserKey = @"SOFTWARE\CastMeNow\ScreenSaver";
    private const string SettingName = "ControllerUrl";

    internal Uri? PlayerUri => ParseControllerUrl(ControllerUrl) is { } controller
        ? new Uri(controller, "/player/")
        : null;

    internal static ScreenSaverSettings Read()
    {
        using var policy = Registry.LocalMachine.OpenSubKey(PolicyKey);
        if (policy?.GetValue(SettingName) is { } managed)
        {
            return new ScreenSaverSettings(managed as string ?? "", Managed: true);
        }

        using var settings = Registry.CurrentUser.OpenSubKey(UserKey);
        return new ScreenSaverSettings(settings?.GetValue(SettingName) as string ?? "", Managed: false);
    }

    private static Uri? ParseControllerUrl(string value)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || uri.HostNameType == UriHostNameType.Unknown
            || uri.AbsolutePath != "/"
            || uri.UserInfo.Length != 0
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0)
        {
            return null;
        }

        return uri;
    }

    internal static void ShowDialog(IntPtr parent)
    {
        var settings = Read();
        using var dialog = new Form
        {
            Text = "Cast Me Now Screen Saver Settings",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = NativeMethods.IsWindow(parent) ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen,
            ClientSize = new Size(490, 133),
            AutoScaleMode = AutoScaleMode.Font,
            MaximizeBox = false,
            MinimizeBox = false
        };
        var description = new Label
        {
            AutoSize = true,
            Location = new Point(12, 14),
            Text = settings.Managed ? "Controller address (managed by your organization)" : "Controller address"
        };
        var address = new TextBox
        {
            Location = new Point(12, 37),
            Width = 466,
            PlaceholderText = "http://castmenow.example.com:5080",
            Text = settings.ControllerUrl,
            ReadOnly = settings.Managed
        };
        var save = new Button { Text = "Save", Location = new Point(315, 86), Size = new Size(78, 27) };
        var cancel = new Button
        {
            Text = settings.Managed ? "Close" : "Cancel",
            Location = new Point(400, 86),
            Size = new Size(78, 27),
            DialogResult = DialogResult.Cancel
        };
        save.Visible = !settings.Managed;
        save.Click += (_, _) =>
        {
            if (ParseControllerUrl(address.Text) is not { } url)
            {
                MessageBox.Show(dialog, "Enter an HTTP or HTTPS controller address, including its port if needed.",
                    dialog.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                address.Focus();
                return;
            }

            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(UserKey);
                key.SetValue(SettingName, url.GetLeftPart(UriPartial.Authority), RegistryValueKind.String);
                dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                MessageBox.Show(dialog, "Windows could not save the controller address.",
                    dialog.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        dialog.Controls.AddRange([description, address, save, cancel]);
        dialog.AcceptButton = settings.Managed ? cancel : save;
        dialog.CancelButton = cancel;
        if (NativeMethods.IsWindow(parent))
        {
            dialog.ShowDialog(new WindowOwner(parent));
        }
        else
        {
            dialog.ShowDialog();
        }
    }

    private sealed record WindowOwner(IntPtr Handle) : IWin32Window;
}
