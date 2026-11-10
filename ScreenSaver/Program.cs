using System.Globalization;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        var parts = args.Length == 0 ? [OfflineProject.IsEmbedded ? "/s" : "/c"] : args[0].Split(':', 2);
        var handleText = parts.Length > 1 ? parts[1] : args.ElementAtOrDefault(1);
        var parent = long.TryParse(handleText, NumberStyles.None, CultureInfo.InvariantCulture, out var handle)
            ? new IntPtr(handle)
            : IntPtr.Zero;
        var mode = parts[0].TrimStart('/', '-').ToLowerInvariant();

        if (mode == "c")
        {
            if (OfflineProject.IsEmbedded)
            {
                MessageBox.Show("This screen saver plays a saved Cast Me Now project from the file.", "Cast Me Now Screen Saver");
            }
            else
            {
                ScreenSaverSettings.ShowDialog(parent);
            }
        }
        else if (mode == "p" && NativeMethods.IsWindow(parent))
        {
            using var project = OfflineProject.Open();
            using var preview = new PlaybackWindow(ScreenSaverSettings.Read(), project, parent);
            Application.Run(preview);
        }
        else if (mode == "s")
        {
            using var project = OfflineProject.Open();
            ShowFullScreen(project);
        }
    }

    private static void ShowFullScreen(OfflineProject? project)
    {
        var displays = Screen.AllScreens;
        var primary = displays.FirstOrDefault(screen => screen.Primary);
        if (primary is null)
        {
            return;
        }

        var covers = new List<Form>();
        Cursor.Hide();
        try
        {
            foreach (var display in displays.Where(screen => !screen.Primary))
            {
                var cover = new Form
                {
                    BackColor = Color.Black,
                    FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    Bounds = display.Bounds,
                    ShowInTaskbar = false,
                    TopMost = true
                };
                covers.Add(cover);
                cover.Show();
            }

            using var saver = new PlaybackWindow(ScreenSaverSettings.Read(), project) { Bounds = primary.Bounds };
            Application.Run(saver);
        }
        finally
        {
            Cursor.Show();
            foreach (var cover in covers)
            {
                cover.Dispose();
            }
        }
    }
}
