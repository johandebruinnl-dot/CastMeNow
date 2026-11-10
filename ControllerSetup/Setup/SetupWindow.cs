using CastMeNow;
using Microsoft.Win32;

internal sealed class SetupWindow : Form
{
    private readonly ComboBox language = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox controllerAddress = new() { Dock = DockStyle.Fill };
    private readonly TextBox dataDirectory = new() { Dock = DockStyle.Fill, PlaceholderText = "Keep the current or default folder" };
    private readonly TextBox listenUrls = new() { Dock = DockStyle.Fill, PlaceholderText = "Keep the current listeners or use localhost" };
    private readonly Button browse = new() { Text = "Browse…", AutoSize = true };
    private readonly Button install = new() { Text = "Install and start", AutoSize = true };
    private readonly Button open = new() { Text = "Open installed app", AutoSize = true };
    private readonly Button cancel = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(520, 0) };
    private readonly ProgressBar progress = new() { Dock = DockStyle.Fill, Height = 12, Style = ProgressBarStyle.Marquee, Visible = false };
    private bool installing;

    internal SetupWindow()
    {
        var upgrading = IsControllerInstalled();
        Text = "Cast Me Now Setup";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(580, 510);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AcceptButton = install;
        CancelButton = cancel;

        var fields = new TableLayoutPanel
        {
            AutoScroll = true,
            ColumnCount = 2,
            RowCount = 16,
            Dock = DockStyle.Fill,
            Padding = new Padding(18)
        };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var row = 0; row < fields.RowCount; row++)
        {
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        var title = NewLabel("Install Cast Me Now");
        title.Font = new Font(Font.FontFamily, 16, FontStyle.Bold);
        AddFullWidth(fields, title, 0);
        AddFullWidth(fields, NewLabel("Set up the Windows controller and add Cast Me Now to Start."), 1);
        if (upgrading)
        {
            language.Items.Add(new LanguageChoice("Keep existing", ""));
        }
        language.Items.AddRange([new LanguageChoice("English", "en"), new LanguageChoice("Nederlands", "nl")]);
        language.SelectedIndex = 0;
        AddFullWidth(fields, NewLabel("Default player language", topMargin: 14), 2);
        AddFullWidth(fields, language, 3);
        AddFullWidth(fields, NewLabel(upgrading ? "Controller address (optional)" : "Controller address (required)", topMargin: 14), 4);
        controllerAddress.PlaceholderText = upgrading ? "Keep the current address" : "controller.example.com";
        AddFullWidth(fields, controllerAddress, 5);
        AddFullWidth(fields, NewLabel("Enter the IPv4 address, IPv6 address, fully qualified domain name, or HTTP(S) origin that players will use."), 6);
        AddFullWidth(fields, NewLabel("Controller data folder (optional)", topMargin: 14), 7);
        fields.Controls.Add(dataDirectory, 0, 8);
        fields.Controls.Add(browse, 1, 8);
        AddFullWidth(fields, NewLabel("Use your existing App_Data folder to keep projects, uploads, and registered players."), 9);
        AddFullWidth(fields, NewLabel("Controller listeners (optional)", topMargin: 14), 10);
        AddFullWidth(fields, listenUrls, 11);
        AddFullWidth(fields, NewLabel("For LAN playback on port 5080, enter http://0.0.0.0:5080."), 12);
        AddFullWidth(fields, progress, 13);
        AddFullWidth(fields, status, 14);

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 15, 0, 0),
            WrapContents = false
        };
        actions.Controls.Add(install);
        actions.Controls.Add(open);
        actions.Controls.Add(cancel);
        AddFullWidth(fields, actions, 15);
        Controls.Add(fields);

        language.AccessibleName = "Default player language";
        controllerAddress.AccessibleName = "Controller address";
        dataDirectory.AccessibleName = "Controller data folder";
        listenUrls.AccessibleName = "Controller listeners";
        browse.Click += (_, _) => BrowseDataDirectory();
        install.Click += async (_, _) => await InstallControllerAsync();
        open.Click += (_, _) => OpenInstalledApp();
        cancel.Click += (_, _) => Close();
        open.Visible = File.Exists(Program.AppShortcut);
        FormClosing += (_, args) => args.Cancel = installing;
    }

    private static bool IsControllerInstalled()
    {
        try
        {
            using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\CastMeNow");
            return service?.GetValue("ImagePath") is string { Length: > 0 };
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return File.Exists(Program.AppShortcut);
        }
    }

    private static Label NewLabel(string text, int topMargin = 3) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(520, 0),
        Margin = new Padding(3, topMargin, 3, 3)
    };

    private static void AddFullWidth(TableLayoutPanel fields, Control control, int row)
    {
        fields.Controls.Add(control, 0, row);
        fields.SetColumnSpan(control, 2);
    }

    private void BrowseDataDirectory()
    {
        using var picker = new FolderBrowserDialog
        {
            Description = "Choose the controller data folder",
            SelectedPath = dataDirectory.Text.Trim(),
            UseDescriptionForTitle = true
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
        {
            dataDirectory.Text = picker.SelectedPath;
        }
    }

    private async Task InstallControllerAsync()
    {
        var address = controllerAddress.Text.Trim();
        try
        {
            if (address.Length > 0)
            {
                ControllerAddress.Normalize(address, "http", 5080);
            }
            else if (!IsControllerInstalled())
            {
                throw new ArgumentException("Enter the controller address that players will use.");
            }
        }
        catch (ArgumentException error)
        {
            status.Text = error.Message;
            controllerAddress.Focus();
            return;
        }

        var path = dataDirectory.Text.Trim();
        if (path.Length > 0 && !Path.IsPathFullyQualified(path))
        {
            status.Text = "Enter the full path to the controller data folder.";
            dataDirectory.Focus();
            return;
        }

        SetInstalling(true);
        var installed = false;
        try
        {
            var urls = listenUrls.Text.Trim();
            var selectedLanguage = ((LanguageChoice)language.SelectedItem!).Code;
            if (WindowsApp.IsAdministrator())
            {
                await Program.InstallAsync(path, urls, address, selectedLanguage);
                installed = true;
            }
            else
            {
                var result = await WindowsApp.RunElevatedAsync(["--install", path, urls, address, selectedLanguage]);
                installed = result == 0;
                status.Text = result is null ? "Installation canceled." : "Check the setup error and try again.";
            }
        }
        catch (Exception error)
        {
            WindowsApp.ShowError(error);
            status.Text = "Check the setup error and try again.";
        }
        finally
        {
            SetInstalling(false);
        }

        if (installed)
        {
            status.Text = "Cast Me Now is installed and running.";
            OpenInstalledApp();
        }
    }

    private void OpenInstalledApp()
    {
        try
        {
            if (!File.Exists(Program.AppShortcut))
            {
                status.Text = "Run setup to add the Cast Me Now Start menu shortcut.";
                return;
            }
            WindowsApp.Open(Program.AppShortcut);
            Close();
        }
        catch (Exception error)
        {
            WindowsApp.ShowError(error);
        }
    }

    private void SetInstalling(bool active)
    {
        installing = active;
        language.Enabled = controllerAddress.Enabled = !active;
        dataDirectory.Enabled = browse.Enabled = listenUrls.Enabled = install.Enabled = open.Enabled = cancel.Enabled = !active;
        progress.Visible = active;
        if (active)
        {
            status.Text = "Installing and starting the controller…";
        }
    }

    private sealed record LanguageChoice(string Label, string Code)
    {
        public override string ToString() => Label;
    }
}
