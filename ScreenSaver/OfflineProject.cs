using System.IO.Compression;
using Microsoft.Web.WebView2.Core;

internal sealed class OfflineProject(string folder, byte[] loop) : IDisposable
{
    private const string ResourceName = "ProjectBundle.zip";
    private const string Host = "castmenow-screensaver.test";
    private static readonly byte[] LocalInfo = "{\"location\":null,\"traffic\":null,\"weather\":null}"u8.ToArray();
    internal static readonly Uri PlayerUri = new($"https://{Host}/player/index.html");

    internal static bool IsEmbedded => typeof(OfflineProject).Assembly.GetManifestResourceInfo(ResourceName) is not null;

    internal static OfflineProject? Open()
    {
        using var bundle = typeof(OfflineProject).Assembly.GetManifestResourceStream(ResourceName);
        if (bundle is null) return null;

        var folder = Directory.CreateTempSubdirectory("CastMeNow-Project-").FullName;
        try
        {
            ZipFile.ExtractToDirectory(bundle, folder);
            return new OfflineProject(folder, File.ReadAllBytes(Path.Combine(folder, "loop.json")));
        }
        catch
        {
            DeleteFolder(folder);
            throw;
        }
    }

    internal void Configure(CoreWebView2 browser, CoreWebView2Environment environment)
    {
        browser.SetVirtualHostNameToFolderMapping(Host, folder, CoreWebView2HostResourceAccessKind.DenyCors);
        browser.AddWebResourceRequestedFilter($"https://{Host}/api/player/*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        browser.WebResourceRequested += (_, args) =>
        {
            var route = new Uri(args.Request.Uri).AbsolutePath;
            var data = route switch
            {
                "/api/player/loop" => loop,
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
