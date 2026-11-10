using System.IO.Compression;
using Microsoft.Web.WebView2.Core;

internal sealed class OfflineProject(string folder, byte[]? legacyLoop) : IDisposable
{
    private const string ResourceName = "ProjectBundle.zip";
    private const string Host = "castmenow-screensaver.test";
    private static readonly byte[] LocalInfo = "{\"location\":null,\"traffic\":null,\"weather\":null}"u8.ToArray();
    internal static readonly Uri PlayerUri = new($"https://{Host}/player/index.html");

    internal static bool HasBundle
    {
        get
        {
            if (typeof(OfflineProject).Assembly.GetManifestResourceInfo(ResourceName) is not null) return true;
            using var executable = OpenExecutable();
            return executable is not null && ScreenSaverBundle.ReadLength(executable) != 0;
        }
    }

    internal static OfflineProject? Open()
    {
        using var embedded = typeof(OfflineProject).Assembly.GetManifestResourceStream(ResourceName);
        using var appended = embedded is null ? OpenAppendedBundle() : null;
        var bundle = embedded ?? appended;
        if (bundle is null) return null;

        var folder = Directory.CreateTempSubdirectory("CastMeNow-Project-").FullName;
        try
        {
            using var archive = new ZipArchive(bundle, ZipArchiveMode.Read, leaveOpen: true);
            if (appended is not null) Validate(archive);
            archive.ExtractToDirectory(folder);
            return new OfflineProject(folder, embedded is null ? null : File.ReadAllBytes(Path.Combine(folder, "loop.json")));
        }
        catch
        {
            DeleteFolder(folder);
            throw;
        }
    }

    private static FileStream? OpenExecutable() => Environment.ProcessPath is { } path ? File.OpenRead(path) : null;

    private static Stream? OpenAppendedBundle()
    {
        var executable = OpenExecutable();
        if (executable is null) return null;
        try
        {
            var length = ScreenSaverBundle.ReadLength(executable);
            if (length > 0)
                return new BundleStream(executable, ScreenSaverBundle.GetBundleOffset(executable.Length, length), length);
        }
        catch
        {
            executable.Dispose();
            throw;
        }
        executable.Dispose();
        return null;
    }

    private static void Validate(ZipArchive archive)
    {
        if (archive.Entries.Count > ScreenSaverBundle.MaximumEntries ||
            archive.GetEntry("loop.json") is not { Length: > 0 and <= ScreenSaverBundle.MaximumLoopBytes } ||
            archive.GetEntry("player/index.html") is null)
            throw new InvalidDataException("The screen saver project bundle is incomplete.");

        var remaining = ScreenSaverBundle.MaximumBytes;
        foreach (var entry in archive.Entries)
        {
            if (entry.Length > remaining) throw new InvalidDataException("The screen saver project bundle is too large.");
            remaining -= entry.Length;
        }
    }

    internal void Configure(CoreWebView2 browser, CoreWebView2Environment environment)
    {
        browser.SetVirtualHostNameToFolderMapping(Host, folder, CoreWebView2HostResourceAccessKind.DenyCors);
        if (legacyLoop is null)
        {
            browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            browser.WebResourceRequested += (_, args) =>
            {
                var uri = new Uri(args.Request.Uri);
                if (uri.Scheme is "blob" or "data" || (uri.Scheme == "https" && uri.Host == Host && uri.IsDefaultPort)) return;
                args.Response = environment.CreateWebResourceResponse(new MemoryStream(), 403, "Offline project", "");
            };
            return;
        }
        browser.AddWebResourceRequestedFilter($"https://{Host}/api/player/*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        browser.WebResourceRequested += (_, args) =>
        {
            var route = new Uri(args.Request.Uri).AbsolutePath;
            var data = route switch
            {
                "/api/player/loop" => legacyLoop,
                "/api/player/local-info" => LocalInfo,
                _ => null
            };
            args.Response = data is null
                ? environment.CreateWebResourceResponse(new MemoryStream(), 204, "No Content", "")
                : environment.CreateWebResourceResponse(new MemoryStream(data, writable: false), 200, "OK",
                    "Content-Type: application/json\r\nCache-Control: no-store");
        };
    }

    public void Dispose() => DeleteFolder(folder);

    private static void DeleteFolder(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
