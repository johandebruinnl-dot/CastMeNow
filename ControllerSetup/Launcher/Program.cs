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
        var startWorker = args is ["--start-service"];
        if (args.Length != 0 && !startWorker)
        {
            throw new ArgumentException("The launcher received an unknown option.");
        }

        if (startWorker)
        {
            WindowsControllerService.Resume();
            return 0;
        }

        var editorUrl = WindowsControllerService.ReadInstalledEditorUrl();
        if (!WindowsControllerService.IsReady(editorUrl))
        {
            if (WindowsApp.IsAdministrator())
            {
                editorUrl = WindowsControllerService.Resume();
            }
            else if (await WindowsApp.RunElevatedAsync(["--start-service"]) is not 0)
            {
                return 1;
            }
            else
            {
                editorUrl = WindowsControllerService.ReadInstalledEditorUrl();
            }
        }

        WindowsApp.Open(editorUrl.AbsoluteUri);
        return 0;
    }
}
