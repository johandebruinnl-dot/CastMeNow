using System.IO.Compression;
using System.Text.Json;

internal sealed partial class PlaylistStore
{
    internal ScreenSaverProject? PrepareScreenSaver(string id, ProjectEdit edit, string defaultLanguage)
    {
        lock (gate)
        {
            var project = FindProject(id);
            if (project is null) return null;
            if (edit.Items is not { Length: >= 1 and <= 200 })
                throw new ArgumentException("Add between 1 and 200 slides to export a screen saver.");

            var name = ProjectName(edit.Name, id);
            var itemIds = new HashSet<string>(StringComparer.Ordinal);
            var items = edit.Items.Select(item => ValidateItem(project, item, itemIds)).ToArray();
            var media = new Dictionary<string, ScreenSaverFile>(StringComparer.Ordinal);

            string? LocalAsset(string? assetId)
            {
                if (assetId is null) return null;
                if (assetId == SampleAssetId) return "/sample.svg";
                if (!media.TryGetValue(assetId, out var entry))
                {
                    var asset = FindAsset(project, assetId)!;
                    var file = FindProjectMediaFile(asset)
                        ?? throw new ArgumentException($"Upload {asset.Name} again before exporting.");
                    var extension = file.ContentType switch
                    {
                        "image/jpeg" => ".jpg",
                        "image/png" => ".png",
                        "image/gif" => ".gif",
                        "image/webp" => ".webp",
                        "video/mp4" => ".mp4",
                        _ => throw new ArgumentException("The project contains unsupported screen saver media.")
                    };
                    entry = new ScreenSaverFile($"media/{media.Count + 1}{extension}", file.Path);
                    media.Add(assetId, entry);
                }

                return "/" + entry.Entry;
            }

            var dutch = defaultLanguage == "nl";
            var slides = items.Select(item => item.Kind == "webpage"
                ? WebpagePlaceholder(Playback(project, item), dutch, offline: true)
                : item.Kind == "room-calendar"
                ? new PlaybackItem("announcement", dutch ? "Ruimtekalender" : "Room calendar",
                    dutch ? "Voor de ruimtekalender is een verbonden speler nodig."
                        : "The room calendar requires a connected player.", item.Seconds)
                : IsLocalSlide(item.Kind)
                ? OfflinePlaceholder(item, dutch)
                : Playback(project, item) with { Url = LocalAsset(item.AssetId), BackgroundUrl = LocalAsset(item.BackgroundAssetId) })
                .ToArray();
            return new ScreenSaverProject(name, slides, media.Values.ToArray(), dutch ? "nl" : "en");
        }
    }

    private static PlaybackItem OfflinePlaceholder(ProjectItem item, bool dutch)
    {
        var title = (item.Kind, dutch) switch
        {
            ("weather-traffic", true) => "Weer en verkeer",
            ("weather-traffic", false) => "Weather and traffic",
            ("traffic", true) => "Verkeer",
            ("traffic", false) => "Traffic",
            (_, true) => "Weer",
            _ => "Weather"
        };
        var message = dutch ? "Deze dia heeft een live controllerverbinding nodig."
            : "This slide requires a live controller connection.";
        var background = item.Kind == "traffic" ? "erasmus-traffic.jpg" : "dutch-polders.jpg";
        return new PlaybackItem("announcement", title, message, item.Seconds, BackgroundUrl: $"/player/backgrounds/{background}");
    }
}

internal sealed record ScreenSaverFile(string Entry, string Path);
internal sealed record ScreenSaverProject(string Name, PlaybackItem[] Slides, ScreenSaverFile[] Media, string DefaultLanguage);

internal static class ScreenSaverExport
{
    private static readonly string[] PlayerFiles =
    [
        "sample.svg",
        "player/index.html", "player/player.js", "player/player.css",
        "player/announcement-templates.css", "player/birthday-slide.js", "player/birthday-slide.css",
        "player/extra-slides.js", "player/extra-slides.css",
        "player/weather-traffic-slide.js", "player/weather-traffic-slide.css",
        "player/calendar-slide.js", "player/calendar-slide.css",
        "assets/brand/cast-dark.png", "assets/brand/dm-sans-variable.ttf", "assets/brand/instrument-sans-variable.ttf",
        "assets/brand/OFL-DM-Sans.txt", "assets/brand/OFL-Instrument-Sans.txt",
        "player/backgrounds/erasmus-traffic.jpg", "player/backgrounds/dutch-polders.jpg",
        "player/brands/eltra.svg", "player/brands/eltra-hero.jpg", "player/brands/eltra-circuits.svg",
        "player/brands/eltra-motion.mp4", "player/brands/vanwees.svg", "player/brands/vanwees-hero.jpg"
    ];

    internal static async Task<IResult> DownloadAsync(ScreenSaverProject project, IWebHostEnvironment environment,
        HttpContext context, ILogger logger)
    {
        const string stubRelativePath = "ScreenSaver/dist/CastMeNow.ScreenSaver.scr";
        var stubPath = Path.Combine(AppContext.BaseDirectory, stubRelativePath);
        if (!File.Exists(stubPath)) stubPath = Path.Combine(environment.ContentRootPath, stubRelativePath);
        if (!File.Exists(stubPath))
            return Results.Problem("This controller build does not include the Windows screen saver exporter.", statusCode: 503);

        FileStream? stub = null;
        FileStream? bundle = null;
        var cancellationToken = context.RequestAborted;
        try
        {
            stub = OpenRead(stubPath);
            if (stub.ReadByte() != 'M' || stub.ReadByte() != 'Z' || ScreenSaverBundle.ReadLength(stub) != 0)
                throw new InvalidDataException("The Windows screen saver template is invalid.");
            stub.Position = 0;

            var files = PlayerFiles.Select(entry => new ScreenSaverFile(entry, Path.Combine(environment.WebRootPath, entry)))
                .Concat(project.Media).ToList();
            var license = Path.Combine(environment.ContentRootPath, "LICENSE");
            if (!File.Exists(license)) license = Path.Combine(AppContext.BaseDirectory, "LICENSE");
            if (File.Exists(license)) files.Add(new ScreenSaverFile("LICENSE", license));
            var loop = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = 1,
                Content = new { DisplayName = project.Name },
                Items = project.Slides,
                project.DefaultLanguage
            }, JsonStateFile.Options);
            if (loop.Length > ScreenSaverBundle.MaximumLoopBytes ||
                files.Sum(file => new FileInfo(file.Path).Length) + loop.Length > ScreenSaverBundle.MaximumBytes)
                throw new ArgumentException("Reduce the project's media to export a screen saver under 2 GB.");

            bundle = new FileStream(Path.Combine(Path.GetTempPath(), $"CastMeNow-ScreenSaver-{Guid.NewGuid():N}.zip"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            using (var archive = new ZipArchive(bundle, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var file in files)
                {
                    await using var input = OpenRead(file.Path);
                    await using var output = archive.CreateEntry(file.Entry, CompressionLevel.NoCompression).Open();
                    await input.CopyToAsync(output, cancellationToken);
                }
                await using var loopEntry = archive.CreateEntry("loop.json", CompressionLevel.Fastest).Open();
                await loopEntry.WriteAsync(loop, cancellationToken);
            }
            if (bundle.Length > ScreenSaverBundle.MaximumBytes)
                throw new ArgumentException("Reduce the project's media to export a screen saver under 2 GB.");

            var footer = ScreenSaverBundle.CreateFooter(bundle.Length);
            bundle.Position = 0;
            context.Response.RegisterForDispose(stub);
            context.Response.RegisterForDispose(bundle);
            return Results.Stream(async response =>
            {
                context.Response.ContentLength = stub.Length + bundle.Length + footer.Length;
                await stub.CopyToAsync(response, cancellationToken);
                await bundle.CopyToAsync(response, cancellationToken);
                await response.WriteAsync(footer, cancellationToken);
            }, "application/octet-stream", DownloadName(project.Name));
        }
        catch (Exception error)
        {
            stub?.Dispose();
            bundle?.Dispose();
            if (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                logger.LogWarning(error, "Could not build the Windows screen saver export.");
                return Results.Problem("Could not read the screen saver template or project media.", statusCode: 503);
            }
            throw;
        }
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static string DownloadName(string name)
    {
        const string invalid = "<>:\"/\\|?*";
        var safe = new string(name.Select(character => char.IsControl(character) || invalid.Contains(character) ? '_' : character)
            .ToArray()).Trim(' ', '.');
        return safe.Length == 0 ? "Cast Me Now Screen Saver.scr" : $"{safe} Screen Saver.scr";
    }
}
