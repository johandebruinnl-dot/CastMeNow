using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Timer = System.Windows.Forms.Timer;

internal sealed class PlaybackWindow : Form
{
    private readonly IntPtr previewParent;
    private readonly OfflineProject? project;
    private readonly Uri? playerUri;
    private readonly Label status = new()
    {
        BackColor = Color.Black,
        ForeColor = Color.White,
        TextAlign = ContentAlignment.MiddleCenter,
        Dock = DockStyle.Fill
    };
    private readonly WebView2 view = new() { DefaultBackgroundColor = Color.Black, Dock = DockStyle.Fill, Visible = false };
    private readonly Timer windowTimer = new() { Interval = 100 };
    private readonly Timer retryTimer = new() { Interval = 5000 };
    private uint? lastInput;
    private long ignoreInputUntil;

    internal PlaybackWindow(ScreenSaverSettings settings, OfflineProject? project, IntPtr previewParent = default)
    {
        this.previewParent = previewParent;
        this.project = project;
        playerUri = project is null ? settings.PlayerUri : OfflineProject.PlayerUri;
        TopLevel = previewParent == IntPtr.Zero;
        BackColor = Color.Black;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = previewParent == IntPtr.Zero;
        Text = "Cast Me Now Screen Saver";
        Controls.Add(view);
        Controls.Add(status);
        status.Text = project is not null ? "Loading saved project…" : playerUri is not null
            ? "Connecting to Cast Me Now…"
            : "Set the Cast Me Now controller address in Settings.";

        windowTimer.Tick += (_, _) => CheckWindow();
        retryTimer.Tick += (_, _) => Navigate();
        if (TopLevel)
        {
            Shown += async (_, _) => await StartPlaybackAsync();
        }
        else
        {
            HandleCreated += (_, _) => BeginInvoke(new Action(async () => await StartPlaybackAsync()));
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            if (previewParent != IntPtr.Zero)
            {
                NativeMethods.SetPreviewParent(parameters, previewParent);
            }

            return parameters;
        }
    }

    private async Task StartPlaybackAsync()
    {
        lastInput = NativeMethods.GetLastInputTime();
        ignoreInputUntil = Environment.TickCount64 + 500;
        CheckWindow();
        if (IsDisposed || Disposing)
        {
            return;
        }

        windowTimer.Start();
        if (playerUri is null)
        {
            return;
        }

        try
        {
            var dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CastMeNow", "ScreenSaver", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder);
            if (IsDisposed || Disposing)
            {
                return;
            }

            await view.EnsureCoreWebView2Async(environment);
            if (IsDisposed || Disposing)
            {
                return;
            }

            var browser = view.CoreWebView2;
            project?.Configure(browser, environment);
            browser.IsMuted = true;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
            browser.Settings.AreDefaultScriptDialogsEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsWebMessageEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            browser.Settings.IsBuiltInErrorPageEnabled = false;
            browser.Settings.IsZoomControlEnabled = false;
            view.AllowExternalDrop = false;
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.DownloadStarting += (_, args) => args.Cancel = true;
            browser.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            browser.NavigationStarting += (_, args) => args.Cancel = !Uri.TryCreate(args.Uri, UriKind.Absolute, out var destination)
                || !playerUri.Equals(destination);
            browser.NavigationCompleted += (_, args) =>
            {
                if (args.IsSuccess && args.HttpStatusCode is >= 200 and < 400)
                {
                    status.Hide();
                    view.Show();
                }
                else
                {
                    view.Hide();
                    status.Text = project is null ? "Waiting for the Cast Me Now controller…" : "Could not open the saved project.";
                    status.Show();
                    if (project is null) retryTimer.Start();
                }
            };
            Navigate();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            status.Text = "Install the Microsoft Edge WebView2 Runtime to play Cast Me Now.";
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            if (!IsDisposed && !Disposing)
            {
                status.Text = "Cast Me Now could not start the player.";
            }
        }
    }

    private void Navigate()
    {
        retryTimer.Stop();
        view.CoreWebView2.Navigate(playerUri!.AbsoluteUri);
    }

    private void CheckWindow()
    {
        if (previewParent != IntPtr.Zero)
        {
            if (NativeMethods.GetPreviewSize(previewParent) is { } size)
            {
                Bounds = new Rectangle(Point.Empty, size);
            }
            else
            {
                Close();
            }

            return;
        }

        var input = NativeMethods.GetLastInputTime();
        if (input is not null && lastInput is not null && input != lastInput && Environment.TickCount64 >= ignoreInputUntil)
        {
            Close();
            return;
        }

        lastInput = input ?? lastInput;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            windowTimer.Dispose();
            retryTimer.Dispose();
        }

        base.Dispose(disposing);
    }
}
