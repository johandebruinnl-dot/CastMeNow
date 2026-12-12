using System.Security.Cryptography;

internal sealed partial class PlaylistStore
{
    private readonly object gate = new();
    private readonly string stateFile;
    private readonly string mediaDirectory;
    private SavedState state;
    private PlayerStatus? player;

    public PlaylistStore(string dataDirectory, string mediaDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        stateFile = Path.Combine(dataDirectory, "playlist.json");
        this.mediaDirectory = mediaDirectory;
        if (File.Exists(stateFile))
        {
            state = JsonStateFile.Read<SavedState>(stateFile);
        }
        else
        {
            var demo = new LoopContent("Test TV", "Welcome to Cast Me Now",
                "This announcement and the sample photo make up your first display loop.",
                6, false, null);
            state = new SavedState(demo, new PublishedPlaylist(1, DateTimeOffset.UtcNow, demo));
        }

        if (state.Projects is null)
        {
            Commit(state with { Projects = MigrateLegacyProject() });
        }
    }

    public ControllerState GetControllerState()
    {
        lock (gate)
        {
            return ControllerSnapshot();
        }
    }

    public SavedState BackupState()
    {
        lock (gate)
        {
            // Legacy loops can store image bytes inline. The configuration backup keeps only state and media references.
            return state with
            {
                Draft = state.Draft with { Photo = null },
                Published = state.Published with { Content = state.Published.Content with { Photo = null } }
            };
        }
    }

    public async Task<ControllerState> Save(LoopEdit edit, IFormFile? videoUpload, bool publish, CancellationToken cancellationToken)
    {
        var displayName = Required(edit.DisplayName, "Display name", 60);
        var title = Required(edit.Title, "Announcement title", 100);
        var message = Required(edit.Message, "Announcement message", 500);
        if (edit.DurationSeconds is < 2 or > 60)
        {
            throw new ArgumentException("Slide duration must be between 2 and 60 seconds.");
        }

        if (edit.RemoveVideo && videoUpload is not null)
        {
            throw new ArgumentException("Choose a replacement video or remove the current video.");
        }

        var uploadedPhoto = edit.ImageDataUrl is null ? null : Photo.Parse(edit.ImageDataUrl, edit.ImageName);
        using var staged = videoUpload is null ? null : await StageVideo(videoUpload, cancellationToken);
        lock (gate)
        {
            var photo = edit.UseSampleImage ? null : uploadedPhoto ?? state.Draft.Photo;
            var video = edit.RemoveVideo ? null : staged?.Video ?? state.Draft.Video;
            var draft = new LoopContent(displayName, title, message, edit.DurationSeconds, edit.PhotoFirst, photo, video);
            var published = publish
                ? new PublishedPlaylist(NextPublicationVersion(), DateTimeOffset.UtcNow, draft)
                : state.Published;
            if (staged is not null) PersistVideo(staged);
            var projects = publish ? CatalogForGlobalPublication(active: null) : Projects;
            Commit(new SavedState(draft, published, projects));
            return ControllerSnapshot();
        }
    }

    public object GetPublishedLoop(int rotationDegrees, long locationRevision, bool localSlides, string? country = null,
        bool birthdaySlides = false, bool eventEmployeeSlides = false, string? deviceId = null, string defaultLanguage = "en",
        bool webpageSlides = false, bool weatherTrafficSlides = false, bool calendarSlides = false)
    {
        lock (gate)
        {
            var scoped = PublicationForDevice(deviceId);
            var active = scoped?.Publication ?? Projects.Active;
            var version = scoped?.Version ?? state.Published.Version;
            var dutch = string.IsNullOrEmpty(country) ? defaultLanguage == "nl"
                : string.Equals(country, "NL", StringComparison.OrdinalIgnoreCase);
            if (active is not null && active.Items.Any(item => (!birthdaySlides && item.Kind == "birthday")
                || (!eventEmployeeSlides && item.Kind is ("event" or "employee")) || (!webpageSlides && item.Kind == "webpage")
                || (!weatherTrafficSlides && item.Kind == "weather-traffic")
                || (!calendarSlides && item.Kind == "room-calendar")))
            {
                active = active with
                {
                    Items = active.Items.Select(item => item.Kind switch
                    {
                        "birthday" when !birthdaySlides => BirthdayFallback(item, dutch),
                        "event" or "employee" when !eventEmployeeSlides => AnnouncementFallback(item),
                        "webpage" when !webpageSlides => WebpagePlaceholder(item, dutch, offline: false),
                        "weather-traffic" when !weatherTrafficSlides => new PlaybackItem("announcement",
                            dutch ? "Weer en verkeer" : "Weather and traffic",
                            dutch ? "Werk deze speler bij om de dia met weer en verkeer te tonen."
                                : "Update this player to show the weather and traffic slide.", item.Seconds),
                        "room-calendar" when !calendarSlides => new PlaybackItem("announcement",
                            dutch ? "Ruimtekalender" : "Room calendar",
                            dutch ? "Werk deze speler bij om de ruimtekalender te tonen."
                                : "Update this player to show the room calendar.", item.Seconds),
                        _ => item
                    }).ToArray()
                };
            }
            var content = active is null ? View(state.Published.Content, "/api/player") : CompatibilityView(active, dutch);
            var items = active?.Items ?? LegacyPlayback(content);
            if (!localSlides)
            {
                items = items.Where(item => !IsLocalSlide(item.Kind)).ToArray();
                if (items.Length == 0)
                {
                    var notice = dutch ? "Werk de speler bij om het weer en verkeer te tonen."
                        : "Weather and traffic are available on an updated player.";
                    items = [new PlaybackItem("announcement", content.DisplayName, notice, LocalSlideSeconds)];
                }
            }

            return new { Version = version, Content = content, Items = items, RotationDegrees = rotationDegrees,
                LocationRevision = locationRevision, Country = country, DefaultLanguage = defaultLanguage };
        }
    }

    private static PlaybackItem WebpagePlaceholder(PlaybackItem item, bool dutch, bool offline) => new("announcement",
        item.Title ?? item.Name ?? (dutch ? "Webpagina" : "Webpage"),
        offline ? (dutch ? "Deze webpagina is beschikbaar in de gepubliceerde afspeellijst."
            : "This webpage is available in the published loop.")
            : (dutch ? "Werk deze speler bij om webpagina's te tonen." : "Update this player to show webpages."),
        item.Seconds);

    private static PlaybackItem BirthdayFallback(PlaybackItem item, bool dutch) => item with
    {
        Kind = "announcement",
        Title = string.IsNullOrEmpty(item.Title) ? (dutch ? "Verjaardagen" : "Birthdays") : item.Title,
        Message = dutch ? "Werk de speler bij om de verjaardagen van deze maand te tonen."
            : "Update this player to show this month's birthdays.",
        Birthdays = null,
        BirthdayHighlightColor = null,
        BirthdayNameColor = null
    };

    private static PlaybackItem AnnouncementFallback(PlaybackItem item)
    {
        var message = item.Message ?? "";
        if (item.Kind == "event")
        {
            var dateTime = string.Join(" ", new[] { item.EventDate, item.EventTime }.Where(value => !string.IsNullOrEmpty(value)));
            message = string.Join("\n", new[] { dateTime, item.EventLocation, item.Message }.Where(value => !string.IsNullOrEmpty(value)));
        }
        if (message.Length > 500)
        {
            var length = char.IsHighSurrogate(message[498]) ? 498 : 499;
            message = message[..length].TrimEnd() + "…";
        }
        return new PlaybackItem("announcement", item.Title, message, item.Seconds,
            BackgroundUrl: item.BackgroundUrl, AnnouncementTemplate: item.AnnouncementTemplate,
            TitleColor: item.TitleColor,
            MessageColor: item.Kind == "event" && string.IsNullOrEmpty(item.Message) ? item.EventDetailsColor : item.MessageColor);
    }

    public (bool Weather, bool Traffic) GetPublishedLocalSlides(string? deviceId = null)
    {
        lock (gate)
        {
            var items = (PublicationForDevice(deviceId)?.Publication ?? Projects.Active)?.Items;
            return (items?.Any(item => item.Kind is "weather" or "weather-traffic") == true,
                items?.Any(item => item.Kind is "traffic" or "weather-traffic") == true);
        }
    }

    public bool IsCalendarSourcePublished(string sourceId, string? deviceId = null)
    {
        if (!Guid.TryParse(sourceId, out var parsed) || parsed == Guid.Empty) return false;
        var normalized = parsed.ToString("N");
        lock (gate)
        {
            var items = (PublicationForDevice(deviceId)?.Publication ?? Projects.Active)?.Items;
            return items?.Any(item => item.Kind == "room-calendar"
                && string.Equals(item.CalendarSourceId, normalized, StringComparison.Ordinal)) == true;
        }
    }

    public Photo? GetDraftImage(string id)
    {
        lock (gate)
        {
            return FindPhoto(state.Draft, id);
        }
    }

    public Photo? GetPublishedImage(string id)
    {
        lock (gate)
        {
            return Projects.Active is null ? FindPhoto(state.Published.Content, id) : null;
        }
    }

    public string? GetVideoPath(string id, bool published)
    {
        lock (gate)
        {
            if (published && Projects.Active is not null) return null;

            var content = published ? state.Published.Content : state.Draft;
            var path = content.Video?.Id == id ? VideoPath(id) : null;
            return path is not null && File.Exists(path) ? path : null;
        }
    }

    public void CheckIn(int version, bool browserOnly)
    {
        lock (gate)
        {
            var latest = browserOnly ? state.Published.Version : LatestPublicationVersion;
            if (version < 1 || version > latest)
            {
                throw new ArgumentException("Unknown playlist version.");
            }

            if (browserOnly)
            {
                player = new PlayerStatus(version, DateTimeOffset.UtcNow);
            }
        }
    }

    private ControllerState ControllerSnapshot() => new(View(state.Draft, "/api/controller"),
        new PublishedStatus(state.Published.Version, state.Published.PublishedAt,
            Projects.Active?.Name ?? state.Published.Content.DisplayName), player);

    private static LoopView View(LoopContent content, string apiPath) => new(content.DisplayName, content.Title,
        content.Message, content.DurationSeconds, content.PhotoFirst,
        content.Photo is { } photo ? $"{apiPath}/image/{photo.Id}" : "/sample.svg", content.Photo?.Name ?? "Sample illustration",
        content.Video is { } video ? $"{apiPath}/video/{video.Id}" : null, content.Video?.Name);

    private static Photo? FindPhoto(LoopContent content, string id) =>
        content.Photo?.Id == id ? content.Photo : null;

    private string VideoPath(string id) => Path.GetFullPath(Path.Combine(mediaDirectory, id + ".mp4"));

    private void PersistVideo(StagedVideo staged)
    {
        var path = VideoPath(staged.Video.Id);
        if (!File.Exists(path)) File.Move(staged.Path, path);
    }

    private void Commit(SavedState updated)
    {
        JsonStateFile.Write(stateFile, updated);
        state = updated;
    }

    private async Task<StagedVideo> StageVideo(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length is < 12 or > Video.MaxBytes)
        {
            throw new ArgumentException("Choose an MP4 file up to 100 MiB.");
        }

        var name = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
        if (!name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose an MP4 file.");
        }

        await using var input = file.OpenReadStream();
        var header = new byte[12];
        await input.ReadExactlyAsync(header, cancellationToken);
        if (!header.AsSpan(4, 4).SequenceEqual("ftyp"u8))
        {
            throw new ArgumentException("This file does not have a valid MP4 header.");
        }

        Directory.CreateDirectory(mediaDirectory);
        var temporaryFile = Path.Combine(mediaDirectory, $"{Guid.NewGuid():N}.upload");
        try
        {
            await using var output = new FileStream(temporaryFile, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, useAsync: true);
            await output.WriteAsync(header, cancellationToken);
            await input.CopyToAsync(output, cancellationToken);
            output.Flush(flushToDisk: true);
            output.Position = 0;
            var hash = await SHA256.HashDataAsync(output, cancellationToken);
            return new StagedVideo(temporaryFile, new Video(Convert.ToHexString(hash), name[..Math.Min(name.Length, 160)]));
        }
        catch
        {
            File.Delete(temporaryFile);
            throw;
        }
    }

    private static string Required(string? value, string field, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{field} must be between 1 and {maxLength} characters.");
        }

        return trimmed;
    }
}

internal sealed record LoopEdit(string? DisplayName, string? Title, string? Message, int DurationSeconds,
    bool PhotoFirst, string? ImageDataUrl, string? ImageName, bool UseSampleImage, bool RemoveVideo = false);
internal sealed record SavedState(LoopContent Draft, PublishedPlaylist Published, ProjectCatalog? Projects = null);
internal sealed record LoopContent(string DisplayName, string Title, string Message, int DurationSeconds, bool PhotoFirst, Photo? Photo, Video? Video = null);
internal sealed record PublishedPlaylist(int Version, DateTimeOffset PublishedAt, LoopContent Content);
internal sealed record LoopView(string DisplayName, string Title, string Message, int DurationSeconds, bool PhotoFirst,
    string ImageUrl, string ImageName, string? VideoUrl, string? VideoName);
internal sealed record PublishedStatus(int Version, DateTimeOffset PublishedAt, string DisplayName);
internal sealed record PlayerStatus(int Version, DateTimeOffset LastSeenAt);
internal sealed record ControllerState(LoopView Draft, PublishedStatus Published, PlayerStatus? Player);

internal sealed record Video(string Id, string Name)
{
    public const long MaxBytes = 100L * 1024 * 1024;
}

internal sealed record StagedVideo(string Path, Video Video) : IDisposable
{
    public void Dispose() => File.Delete(Path);
}

internal sealed record Photo(string Id, string Name, string ContentType, byte[] Bytes)
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public static Photo Parse(string dataUrl, string? fileName)
    {
        var separator = dataUrl.IndexOf(',');
        if (separator < 0 || dataUrl.Length - separator - 1 > (MaxBytes + 2) / 3 * 4)
        {
            throw new ArgumentException("Choose an image up to 5 MiB.");
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(dataUrl[(separator + 1)..]);
        }
        catch (FormatException)
        {
            throw new ArgumentException("The image upload could not be decoded.");
        }

        var photo = FromBytes(bytes, fileName);
        if (dataUrl[..separator] != $"data:{photo.ContentType};base64")
        {
            throw new ArgumentException("The image data does not match its declared format.");
        }

        return photo;
    }

    public static Photo FromBytes(byte[] bytes, string? fileName)
    {
        if (bytes.Length > MaxBytes)
        {
            throw new ArgumentException("Choose an image up to 5 MiB.");
        }

        var data = bytes.AsSpan();
        var contentType = data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? "image/png"
            : data.StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ? "image/jpeg"
            : data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8) ? "image/gif"
            : data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
            : throw new ArgumentException("Choose a PNG, JPEG, GIF, or WebP image.");
        var name = string.IsNullOrWhiteSpace(fileName) ? "Uploaded photo" : fileName.Trim();
        return new Photo(Convert.ToHexString(SHA256.HashData(bytes)), name[..Math.Min(name.Length, 120)], contentType, bytes);
    }
}
