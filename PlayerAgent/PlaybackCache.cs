using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class PlaybackCache
{
    private const long MaxImageBytes = 10 * 1024 * 1024;
    private const long MaxVideoBytes = 512 * 1024 * 1024;
    private const long MaxWebpageBytes = 5 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<string, string> MediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".svg"] = "image/svg+xml",
        [".mp4"] = "video/mp4",
        [".html"] = "text/html"
    };

    private readonly string mediaDirectory;
    private readonly string manifestFile;
    private CachedPlaylist? active;

    public PlaybackCache(string dataDirectory, Uri controller)
    {
        Controller = controller;
        mediaDirectory = Path.Combine(dataDirectory, "media");
        manifestFile = Path.Combine(dataDirectory, "active.json");
        Directory.CreateDirectory(mediaDirectory);

        var identityFile = Path.Combine(dataDirectory, "device-id");
        if (!File.Exists(identityFile))
        {
            File.WriteAllText(identityFile + ".tmp", Guid.NewGuid().ToString("D"));
            File.Move(identityFile + ".tmp", identityFile);
        }
        DeviceId = Guid.Parse(File.ReadAllText(identityFile));
        active = LoadSnapshot();
    }

    public Uri Controller { get; }
    public Guid DeviceId { get; }

    public Playlist? LocalPlaylist()
    {
        var snapshot = Volatile.Read(ref active);
        if (snapshot is null) return null;

        string? LocalUrl(string? url) => url is not null && snapshot.Assets.TryGetValue(url, out var name)
            ? $"/api/player/media/{snapshot.Id:D}/{name}"
            : null;

        return snapshot.Source with
        {
            RotationDegrees = snapshot.Source.RotationDegrees == 90 ? 90 : 0,
            Content = snapshot.Source.Content is { } legacy ? legacy with
            {
                ImageUrl = LocalUrl(legacy.ImageUrl),
                VideoUrl = LocalUrl(legacy.VideoUrl)
            } : null,
            Items = snapshot.Source.Items?.Select(item => item with
            {
                Url = item.Kind == "webpage" && IsRemoteWebpage(item.Url) ? item.Url : LocalUrl(item.Url),
                BackgroundUrl = LocalUrl(item.BackgroundUrl)
            }).ToArray()
        };
    }

    public MediaAsset? FindMedia(Guid id, string name)
    {
        if (name != Path.GetFileName(name) || !int.TryParse(Path.GetFileNameWithoutExtension(name), out _)
            || !MediaTypes.TryGetValue(Path.GetExtension(name), out var contentType)) return null;

        var path = Path.Combine(SnapshotDirectory(id), name);
        return File.Exists(path) ? new MediaAsset(path, contentType) : null;
    }

    public async Task<bool> Update(HttpClient client, Playlist playlist, CancellationToken cancellationToken)
    {
        var previous = Volatile.Read(ref active);
        playlist = playlist with { RotationDegrees = playlist.RotationDegrees == 90 ? 90 : 0 };
        if (playlist.Version < 1 || playlist.Items is { Length: 0 }
            || (playlist.Items is null && playlist.Content is not { DurationSeconds: >= 2 and <= 60 }))
        {
            throw new InvalidDataException("The controller returned an invalid playlist.");
        }

        if (previous is not null && playlist.Version == previous.Source.Version)
        {
            var itemsChanged = !SameItems(playlist.Items, previous.Source.Items) || playlist.Content != previous.Source.Content;
            if (!itemsChanged || PlaylistAssets(playlist).All(asset => asset.Url is not null && previous.Assets.ContainsKey(asset.Url)))
            {
                if (itemsChanged || playlist.RotationDegrees != previous.Source.RotationDegrees.GetValueOrDefault()
                    || playlist.LocationRevision.GetValueOrDefault() != previous.Source.LocationRevision.GetValueOrDefault()
                    || !string.Equals(playlist.Country, previous.Source.Country, StringComparison.Ordinal)
                    || !string.Equals(playlist.DefaultLanguage, previous.Source.DefaultLanguage, StringComparison.Ordinal))
                {
                    await Commit(previous with { Source = playlist }, cancellationToken);
                }
                return false;
            }
        }

        var id = Guid.NewGuid();
        var directory = SnapshotDirectory(id);
        Directory.CreateDirectory(directory);
        try
        {
            var assets = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (url, kind) in PlaylistAssets(playlist))
            {
                if (url is null) throw new InvalidDataException("A playlist asset is missing its URL.");
                if (!assets.TryGetValue(url, out var name))
                {
                    assets[url] = await Download(client, url, directory, assets.Count, kind, cancellationToken);
                }
                else if (MediaKind(Path.GetExtension(name)) != kind)
                {
                    throw new InvalidDataException("A playlist asset was used with incompatible media kinds.");
                }
            }

            var snapshot = new CachedPlaylist(id, Controller, playlist, assets);
            await Commit(snapshot, cancellationToken);
        }
        catch
        {
            TryDeleteSnapshot(directory);
            throw;
        }

        foreach (var oldDirectory in Directory.EnumerateDirectories(mediaDirectory))
        {
            if (Guid.TryParseExact(Path.GetFileName(oldDirectory), "N", out var oldId) && oldId != id && oldId != previous?.Id)
            {
                TryDeleteSnapshot(oldDirectory);
            }
        }
        return true;
    }

    private async Task Commit(CachedPlaylist snapshot, CancellationToken cancellationToken)
    {
        await using (var file = File.Create(manifestFile + ".tmp"))
        {
            await JsonSerializer.SerializeAsync(file, snapshot, JsonOptions, cancellationToken);
            file.Flush(flushToDisk: true);
        }
        File.Move(manifestFile + ".tmp", manifestFile, overwrite: true);
        Volatile.Write(ref active, snapshot);
    }

    private static bool IsRemoteWebpage(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo);

    private static string MediaKind(string extension) => extension switch
    {
        ".mp4" => "video",
        ".html" => "webpage",
        _ => "image"
    };

    private static IEnumerable<(string? Url, string Kind)> PlaylistAssets(Playlist playlist)
    {
        if (playlist.Items is null)
        {
            yield return (playlist.Content!.ImageUrl, "image");
            if (playlist.Content.VideoUrl is { } videoUrl) yield return (videoUrl, "video");
            yield break;
        }

        foreach (var item in playlist.Items)
        {
            switch (item.Kind)
            {
                case "announcement":
                case "birthday":
                case "event":
                case "employee":
                    if (item.BackgroundUrl is { } background) yield return (background, "image");
                    break;
                case "image":
                    yield return (item.Url, "image");
                    break;
                case "video":
                    yield return (item.Url, "video");
                    break;
                case "webpage":
                    if (!IsRemoteWebpage(item.Url)) yield return (item.Url, "webpage");
                    break;
                case "traffic":
                case "weather":
                case "weather-traffic":
                    break;
                case "room-calendar":
                    if (item.CalendarSourceId is not null && !Guid.TryParseExact(item.CalendarSourceId, "N", out _))
                        throw new InvalidDataException("The calendar source reference was invalid.");
                    break;
                default:
                    throw new InvalidDataException("The playlist contains an unsupported item.");
            }
        }
    }

    private static bool SameItems(PlaylistItem[]? left, PlaylistItem[]? right)
    {
        if (left is null || right is null) return left == right;
        if (left.Length != right.Length) return false;

        for (var index = 0; index < left.Length; index++)
        {
            var first = left[index];
            var second = right[index];
            if (first == second) continue;
            if ((first with { Birthdays = null }) != (second with { Birthdays = null })
                || !(first.Birthdays ?? []).SequenceEqual(second.Birthdays ?? [])) return false;
        }

        return true;
    }

    private async Task<string> Download(HttpClient client, string path, string directory, int index, string kind, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/') || path.StartsWith("//") || path.Contains('\\')
            || !Uri.TryCreate(Controller, path, out var mediaUrl) || mediaUrl.GetLeftPart(UriPartial.Authority) != Controller.GetLeftPart(UriPartial.Authority))
        {
            throw new InvalidDataException("A playlist media URL was outside the controller.");
        }

        using var response = await client.GetAsync(mediaUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var extension = MediaTypes.FirstOrDefault(pair => string.Equals(pair.Value, mediaType, StringComparison.OrdinalIgnoreCase)).Key;
        if (extension is null || MediaKind(extension) != kind)
        {
            throw new InvalidDataException("A playlist asset was not a supported image, MP4, or HTML page.");
        }

        var maximum = kind switch { "video" => MaxVideoBytes, "webpage" => MaxWebpageBytes, _ => MaxImageBytes };
        if (response.Content.Headers.ContentLength > maximum)
        {
            throw new InvalidDataException("A playlist asset exceeded the download limit.");
        }

        var name = FormattableString.Invariant($"{index}{extension}");
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = File.Create(Path.Combine(directory, name));
        var buffer = new byte[64 * 1024];
        long bytesWritten = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, cancellationToken)) != 0)
        {
            bytesWritten += count;
            if (bytesWritten > maximum) throw new InvalidDataException("A playlist asset exceeded the download limit.");
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
        }
        if (bytesWritten == 0) throw new InvalidDataException("A playlist asset was empty.");
        output.Flush(flushToDisk: true);
        return name;
    }

    private CachedPlaylist? LoadSnapshot()
    {
        if (!File.Exists(manifestFile)) return null;
        try
        {
            using var file = File.OpenRead(manifestFile);
            var snapshot = JsonSerializer.Deserialize<CachedPlaylist>(file, JsonOptions);
            return snapshot is not null && snapshot.Controller == Controller && snapshot.Source is not null
                && snapshot.Assets is not null && snapshot.Assets.Values.All(name => FindMedia(snapshot.Id, name) is not null)
                ? snapshot : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string SnapshotDirectory(Guid id) => Path.Combine(mediaDirectory, id.ToString("N"));

    private static void TryDeleteSnapshot(string directory)
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory))
            {
                if (int.TryParse(Path.GetFileNameWithoutExtension(path), out _) && MediaTypes.ContainsKey(Path.GetExtension(path)))
                {
                    File.Delete(path);
                }
            }
            Directory.Delete(directory);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed record Playlist(int Version, LoopContent? Content, PlaylistItem[]? Items, int? RotationDegrees = null,
    int? LocationRevision = null, string? Country = null, string? DefaultLanguage = null);
internal sealed record LoopContent(string DisplayName, string Title, string Message, int DurationSeconds,
    bool PhotoFirst, string? ImageUrl, string ImageName, string? VideoUrl, string? VideoName);
internal sealed record PlaylistItem(string Kind, string? Title, string? Message, int? Seconds, string? Url, string? Name,
    string? BackgroundUrl, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnnouncementTemplate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BirthdayEntry[]? Birthdays = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BirthdayHighlightColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TitlePosition = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TitleScale = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MessageScale = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HideAnnouncementLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BirthdayTextScale = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BirthdayCentered = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EventDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EventTime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EventLocation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EmployeePhotoSide = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EmployeePhotoPosition = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? EmployeeScroll = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TitleColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MessageColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EventDetailsColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BirthdayNameColor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CalendarSourceId = null);
internal sealed record BirthdayEntry(string Name, string Date);
internal sealed record CachedPlaylist(Guid Id, Uri Controller, Playlist Source, Dictionary<string, string> Assets);
internal sealed record MediaAsset(string Path, string ContentType);
