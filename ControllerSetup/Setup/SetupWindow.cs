using CastMeNow;
using Microsoft.Win32;
using System.Runtime.InteropServices;

internal sealed class SetupWindow : Form
{
    private static readonly Color Canvas = Color.FromArgb(17, 21, 34);
    private static readonly Color Panel = Color.FromArgb(26, 32, 48);
    private static readonly Color Field = Color.FromArgb(34, 43, 60);
    private static readonly Color Line = Color.FromArgb(52, 60, 80);
    private static readonly Color Ink = Color.FromArgb(244, 246, 252);
    private static readonly Color Muted = Color.FromArgb(190, 199, 215);
    private static readonly Color Accent = Color.FromArgb(246, 148, 44);
    private readonly Font bodyFont = new("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Font titleFont = new("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Point);
    private readonly PictureBox brandLogo = new() { SizeMode = PictureBoxSizeMode.Zoom, TabStop = false };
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
        Text = "Cast.meNOW! Setup";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = bodyFont;
        AutoScaleDimensions = new SizeF(96, 96);
        BackColor = Canvas;
        ForeColor = Ink;
        ClientSize = new Size(660, 700);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AcceptButton = install;
        CancelButton = cancel;

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(22, 14, 22, 10),
            BackColor = Canvas
        };
        brandLogo.Image = LoadBrandLogo();
        brandLogo.Size = new Size(300, 100);
        brandLogo.Margin = new Padding(0, 0, 0, 6);
        brandLogo.AccessibleName = "Cast.meNOW!";
        brandLogo.AccessibleRole = AccessibleRole.Graphic;
        header.Controls.Add(brandLogo);
        var title = NewLabel(upgrading ? "Update your controller" : "Set up your controller", topMargin: 0);
        title.Font = titleFont;
        header.Controls.Add(title);
        var introduction = NewLabel("Install the Windows controller and add it to Start.");
        introduction.ForeColor = Muted;
        header.Controls.Add(introduction);

        var fields = new TableLayoutPanel
        {
            AutoScroll = true,
            ColumnCount = 2,
            RowCount = 11,
            Dock = DockStyle.Fill,
            Padding = new Padding(22, 6, 22, 12),
            BackColor = Canvas
        };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var row = 0; row < fields.RowCount; row++)
        {
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        if (upgrading)
        {
            language.Items.Add(new LanguageChoice("Keep existing", ""));
        }
        language.Items.AddRange([new LanguageChoice("English", "en"), new LanguageChoice("Nederlands", "nl")]);
        language.SelectedIndex = 0;
        AddFullWidth(fields, NewLabel("Default player language", topMargin: 0), 0);
        AddFullWidth(fields, language, 1);
        AddFullWidth(fields, NewLabel(upgrading ? "Controller address (optional)" : "Controller address (required)", topMargin: 14), 2);
        controllerAddress.PlaceholderText = upgrading ? "Keep the current address" : "controller.example.com";
        AddFullWidth(fields, controllerAddress, 3);
        AddFullWidth(fields, Hint("Enter the IPv4 address, IPv6 address, fully qualified domain name, or HTTP(S) origin that players will use."), 4);
        AddFullWidth(fields, NewLabel("Controller data folder (optional)", topMargin: 14), 5);
        fields.Controls.Add(dataDirectory, 0, 6);
        fields.Controls.Add(browse, 1, 6);
        AddFullWidth(fields, Hint("Use your existing App_Data folder to keep projects, uploads, and registered players."), 7);
        AddFullWidth(fields, NewLabel("Controller listeners (optional)", topMargin: 14), 8);
        AddFullWidth(fields, listenUrls, 9);
        AddFullWidth(fields, Hint("For LAN playback on port 5080, enter http://0.0.0.0:5080."), 10);

        foreach (var input in new TextBox[] { controllerAddress, dataDirectory, listenUrls })
        {
            input.BackColor = Field;
            input.ForeColor = Ink;
            input.BorderStyle = BorderStyle.FixedSingle;
            input.Margin = new Padding(3, 5, 3, 3);
        }
        language.BackColor = Field;
        language.ForeColor = Ink;
        language.FlatStyle = FlatStyle.Flat;
        language.DrawMode = DrawMode.OwnerDrawFixed;
        language.ItemHeight = (int)Math.Ceiling(Font.GetHeight()) + 6;
        language.DrawItem += (_, args) =>
        {
            if (args.Index < 0) return;
            using var background = new SolidBrush(Field);
            args.Graphics.FillRectangle(background, args.Bounds);
            TextRenderer.DrawText(args.Graphics, language.GetItemText(language.Items[args.Index]), language.Font,
                args.Bounds, Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            args.DrawFocusRectangle();
        };
        language.Margin = new Padding(3, 5, 3, 3);
        StyleButton(browse);
        StyleButton(install, primary: true);
        StyleButton(open);
        StyleButton(cancel);

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 9, 0, 0),
            WrapContents = false
        };
        actions.Controls.Add(install);
        actions.Controls.Add(open);
        actions.Controls.Add(cancel);
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(22, 13, 22, 17),
            BackColor = Panel
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        progress.ForeColor = Accent;
        progress.BackColor = Canvas;
        progress.AccessibleName = "Installation progress";
        status.MaximumSize = new Size(610, 0);
        status.ForeColor = Muted;
        status.AccessibleName = "Installation status";
        footer.Controls.Add(progress, 0, 0);
        footer.Controls.Add(status, 0, 1);
        footer.Controls.Add(actions, 0, 2);
        Controls.Add(fields);
        Controls.Add(footer);
        Controls.Add(header);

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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            brandLogo.Image?.Dispose();
            bodyFont.Dispose();
            titleFont.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnLoad(EventArgs args)
    {
        base.OnLoad(args);
        FitToWorkingArea(Screen.FromControl(this).WorkingArea);
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        var enabled = 1;
        DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private void FitToWorkingArea(Rectangle area)
    {
        var maximum = new Size(Math.Max(1, area.Width - 16), Math.Max(1, area.Height - 16));
        if (Width > maximum.Width || Height > maximum.Height)
        {
            var logoHeight = (int)Math.Round(54 * DeviceDpi / 96d);
            brandLogo.Size = new Size(logoHeight * 3, logoHeight);
            Size = new Size(Math.Min(Width, maximum.Width), Math.Min(Height, maximum.Height));
        }
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
    }

    private static Image LoadBrandLogo()
    {
        using var stream = typeof(SetupWindow).Assembly.GetManifestResourceStream("CastMeNow.SetupLogo.png")
            ?? throw new InvalidOperationException("The installer brand image is missing.");
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    private static void StyleButton(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = primary ? Accent : Field;
        button.ForeColor = primary ? Canvas : Ink;
        button.FlatAppearance.BorderColor = primary ? Accent : Line;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(255, 182, 94) : Color.FromArgb(45, 56, 76);
        button.Padding = new Padding(10, 5, 10, 5);
        button.MinimumSize = new Size(0, 35);
        button.UseVisualStyleBackColor = false;
    }

    private static Label Hint(string text)
    {
        var label = NewLabel(text);
        label.ForeColor = Muted;
        return label;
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
        MaximumSize = new Size(600, 0),
        ForeColor = Ink,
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
            status.Text = "Cast.meNOW! is installed and running.";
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
