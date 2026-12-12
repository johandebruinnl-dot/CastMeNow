using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

internal sealed partial class PlaylistStore
{
    private const string SampleAssetId = "sample-illustration";
    private const int DefaultSeconds = 6;
    private const int LocalSlideSeconds = 10;
    private ProjectCatalog Projects => state.Projects!;

    public object GetProjects()
    {
        lock (gate)
        {
            return new
            {
                Projects = Projects.Saved.OrderByDescending(project => project.UpdatedAt)
                    .Select(project => new { project.Id, project.Name, project.UpdatedAt }).ToArray(),
                ActiveProjectId = Projects.Active?.ProjectId,
                PublishedVersion = state.Published.Version,
                Publications = ScopedPublications.Select(published => new
                {
                    published.TargetType, published.TargetId, published.Publication.ProjectId, published.Version
                }).ToArray()
            };
        }
    }

    public object CreateProject(ProjectCreate edit)
    {
        lock (gate)
        {
            var name = ProjectName(edit.Name);
            var project = new MediaProject(NewId(), name, DateTimeOffset.UtcNow, [], []);
            Commit(state with { Projects = Projects with { Saved = [.. Projects.Saved, project] } });
            return ProjectDetail(project);
        }
    }

    public object? GetProject(string id)
    {
        lock (gate)
        {
            return FindProject(id) is { } project ? ProjectDetail(project) : null;
        }
    }

    public object? CopyProject(string id, ProjectCreate edit)
    {
        lock (gate)
        {
            var source = FindProject(id);
            if (source is null) return null;

            var copy = source with
            {
                Id = NewId(),
                Name = ProjectName(edit.Name),
                UpdatedAt = DateTimeOffset.UtcNow,
                Items = source.Items.Select(item => item with
                {
                    Id = NewId(),
                    Birthdays = item.Birthdays?.ToArray()
                }).ToArray(),
                Media = source.Media.ToArray()
            };
            Commit(state with { Projects = Projects with { Saved = [.. Projects.Saved, copy] } });
            return ProjectDetail(copy);
        }
    }

    public object? SaveProject(string id, ProjectEdit edit)
    {
        lock (gate)
        {
            var project = FindProject(id);
            if (project is null) return null;

            var name = ProjectName(edit.Name, id);
            if (edit.Items is null || edit.Items.Length > 200)
            {
                throw new ArgumentException("A project can have up to 200 loop items.");
            }

            var itemIds = new HashSet<string>(StringComparer.Ordinal);
            var items = edit.Items.Select(item => ValidateItem(project, item, itemIds)).ToArray();
            var updated = project with { Name = name, Items = items, UpdatedAt = DateTimeOffset.UtcNow };
            SaveProject(updated);
            return ProjectDetail(updated);
        }
    }

    public ProjectDeletion DeleteProject(string id)
    {
        lock (gate)
        {
            if (FindProject(id) is null) return ProjectDeletion.Missing;
            if (Projects.Active?.ProjectId == id || ScopedPublications.Any(published => published.Publication.ProjectId == id))
                return ProjectDeletion.Published;

            var saved = Projects.Saved.Where(project => project.Id != id).ToArray();
            Commit(state with { Projects = Projects with { Saved = saved } });
            return ProjectDeletion.Deleted;
        }
    }

    public async Task<ProjectAssetView?> UploadProjectAsset(string id, IFormFile file, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (FindProject(id) is null) return null;
        }

        var name = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
        var isVideo = name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
        var isWebpage = Path.GetExtension(name).ToLowerInvariant() is ".html" or ".htm";
        using var staged = isVideo ? await StageVideo(file, cancellationToken) : null;
        var webpage = isWebpage ? await ReadProjectWebpage(file, cancellationToken) : null;
        var image = isVideo || isWebpage ? null : await ReadProjectPhoto(file, name, cancellationToken);
        var asset = staged is not null
            ? new ProjectAsset(staged.Video.Id, "video", staged.Video.Name, "video/mp4")
            : webpage is not null
                ? new ProjectAsset("html-" + Convert.ToHexString(SHA256.HashData(webpage)).ToLowerInvariant(), "webpage", name, "text/html")
                : ImageAsset(image!);

        lock (gate)
        {
            var project = FindProject(id);
            if (project is null) return null;
            if (staged is not null) PersistVideo(staged);
            else if (webpage is not null) PersistProjectWebpage(asset.Id, webpage);
            else PersistProjectImage(image!);

            var existing = FindAsset(project, asset.Id);
            if (existing is not null) return ProjectMediaView(id, existing);

            SaveProject(project with { Media = [.. project.Media, asset], UpdatedAt = DateTimeOffset.UtcNow });
            return ProjectMediaView(id, asset);
        }
    }

    public object? PublishProject(string id, PublishTarget? target = null)
    {
        lock (gate)
        {
            var project = FindProject(id);
            if (project is null) return null;
            var (targetType, targetId) = ValidatePublishTarget(target);
            if (project.Items.Length == 0) throw new ArgumentException("Add at least one item to the loop before publishing.");

            var assetIds = project.Items.SelectMany(item => new[] { item.AssetId, item.BackgroundAssetId }).ToHashSet();
            var media = project.Media.Where(asset => assetIds.Contains(asset.Id)).ToArray();
            var missing = media.FirstOrDefault(asset => asset.Id != SampleAssetId && FindProjectMediaFile(asset) is null);
            if (missing is not null) throw new ArgumentException($"Upload {missing.Name} again before publishing.");

            var active = new ProjectPublication(id, project.Name, project.Items.Select(item => Playback(project, item)).ToArray(), media);
            var version = NextPublicationVersion();
            if (targetType == "all")
            {
                var published = state.Published with { Version = version, PublishedAt = DateTimeOffset.UtcNow };
                Commit(state with { Published = published, Projects = CatalogForGlobalPublication(active) });
            }
            else
            {
                var previous = ScopedPublications.Where(published => published.TargetType != targetType || published.TargetId != targetId);
                var publication = new ScopedProjectPublication(targetType, targetId!, version, active);
                Commit(state with
                {
                    Projects = Projects with { ScopedPublications = [.. previous, publication], LatestPublicationVersion = version }
                });
            }
            return new { Version = version, ProjectId = id, TargetType = targetType, TargetId = targetId };
        }
    }

    public ProjectMediaFile? GetProjectMedia(string projectId, string assetId)
    {
        lock (gate)
        {
            var project = FindProject(projectId);
            return project is null ? null : FindProjectMediaFile(FindAsset(project, assetId));
        }
    }

    public ProjectMediaFile? GetPublishedProjectMedia(string assetId)
    {
        lock (gate)
        {
            var asset = Projects.Active?.Media.FirstOrDefault(asset => asset.Id == assetId)
                ?? ScopedPublications.SelectMany(published => published.Publication.Media).FirstOrDefault(asset => asset.Id == assetId);
            return FindProjectMediaFile(asset);
        }
    }

    private ProjectCatalog MigrateLegacyProject()
    {
        var draft = state.Draft;
        var assets = new Dictionary<string, ProjectAsset>();
        var image = AddLegacyAssets(draft);
        AddLegacyAssets(state.Published.Content);

        var announcement = new ProjectItem(NewId(), "announcement", draft.Title, draft.Message, draft.DurationSeconds);
        var photoItem = new ProjectItem(NewId(), "image", Seconds: draft.DurationSeconds, AssetId: image);
        var items = new List<ProjectItem>(draft.PhotoFirst ? [photoItem, announcement] : [announcement, photoItem]);
        if (draft.Video is { } video)
        {
            items.Add(new ProjectItem(NewId(), "video", AssetId: video.Id));
        }

        var project = new MediaProject(NewId(), draft.DisplayName, DateTimeOffset.UtcNow, items.ToArray(), assets.Values.ToArray());
        return new ProjectCatalog([project]);

        string AddLegacyAssets(LoopContent content)
        {
            var asset = content.Photo is { } photo ? ImageAsset(photo) : new ProjectAsset(
                SampleAssetId, "image", "Sample illustration", "image/svg+xml");
            if (assets.TryAdd(asset.Id, asset) && content.Photo is { } uploaded) PersistProjectImage(uploaded);
            if (content.Video is { } video)
            {
                assets.TryAdd(video.Id, new ProjectAsset(video.Id, "video", video.Name, "video/mp4"));
            }

            return asset.Id;
        }
    }

    private static PlaybackItem[] LegacyPlayback(LoopView content)
    {
        var announcement = new PlaybackItem("announcement", content.Title, content.Message, content.DurationSeconds);
        var image = new PlaybackItem("image", Seconds: content.DurationSeconds, Url: content.ImageUrl, Name: content.ImageName);
        PlaybackItem[] items = content.PhotoFirst ? [image, announcement] : [announcement, image];
        return content.VideoUrl is null ? items : [.. items, new PlaybackItem("video", Url: content.VideoUrl, Name: content.VideoName)];
    }

    private static LoopView CompatibilityView(ProjectPublication active, bool dutch)
    {
        var announcementIndex = Array.FindIndex(active.Items, item => item.Kind == "announcement");
        var imageIndex = Array.FindIndex(active.Items, item => item.Kind == "image");
        var announcement = announcementIndex < 0 ? null : active.Items[announcementIndex];
        var image = imageIndex < 0 ? null : active.Items[imageIndex];
        var video = active.Items.FirstOrDefault(item => item.Kind == "video");
        return new LoopView(active.Name, announcement?.Title ?? active.Name, announcement?.Message ?? "",
            announcement?.Seconds ?? image?.Seconds ?? DefaultSeconds,
            imageIndex >= 0 && (announcementIndex < 0 || imageIndex < announcementIndex),
            image?.Url ?? announcement?.BackgroundUrl ?? "/sample.svg",
            image?.Name ?? (dutch ? "Projectafbeelding" : "Project image"), video?.Url, video?.Name);
    }

    private static ProjectItem ValidateItem(MediaProject project, ProjectItem? item, HashSet<string> itemIds)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Id) || item.Id.Length > 100 || item.Id.Any(char.IsControl)
            || !itemIds.Add(item.Id))
        {
            throw new ArgumentException("Every loop item needs a unique ID.");
        }

        if (item.Kind == "video")
        {
            return new ProjectItem(item.Id, "video", AssetId: RequireAsset(project, item.AssetId, "video").Id);
        }

        var seconds = item.Seconds ?? item.Kind switch
        {
            "webpage" or "weather-traffic" or "room-calendar" => 30,
            "traffic" or "weather" => LocalSlideSeconds,
            _ => DefaultSeconds
        };
        if (seconds is < 2 or > 60) throw new ArgumentException("Slide duration must be between 2 and 60 seconds.");
        if (IsLocalSlide(item.Kind)) return new ProjectItem(item.Id, item.Kind, Seconds: seconds);

        if (item.Kind == "room-calendar")
        {
            var sourceId = item.CalendarSourceId?.Trim();
            if (string.IsNullOrEmpty(sourceId)) sourceId = null;
            else if (!Guid.TryParse(sourceId, out var sourceGuid) || sourceGuid == Guid.Empty)
                throw new ArgumentException("Choose a configured calendar source.");
            else sourceId = sourceGuid.ToString("N");
            return new ProjectItem(item.Id, "room-calendar", Seconds: seconds, CalendarSourceId: sourceId);
        }

        if (item.Kind == "image")
        {
            return new ProjectItem(item.Id, "image", Seconds: seconds, AssetId: RequireAsset(project, item.AssetId, "image").Id);
        }

        if (item.Kind == "webpage")
        {
            var webpageTitle = item.Title?.Trim();
            if (webpageTitle?.Length > 100 || webpageTitle?.Any(char.IsControl) == true)
                throw new ArgumentException("Use up to 100 characters for the webpage name.");
            if (string.IsNullOrEmpty(webpageTitle)) webpageTitle = null;
            var websiteUrl = item.WebsiteUrl?.Trim();
            if (!string.IsNullOrEmpty(websiteUrl))
            {
                if (!string.IsNullOrEmpty(item.AssetId)) throw new ArgumentException("Choose a website URL or an uploaded HTML page.");
                if (websiteUrl.Length > 4096 || websiteUrl.Any(char.IsControl)
                    || !Uri.TryCreate(websiteUrl, UriKind.Absolute, out var uri)
                    || uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host)
                    || !string.IsNullOrEmpty(uri.UserInfo))
                    throw new ArgumentException("Enter an HTTP or HTTPS website URL without embedded credentials.");
                return new ProjectItem(item.Id, "webpage", webpageTitle, Seconds: seconds, WebsiteUrl: uri.AbsoluteUri);
            }
            return new ProjectItem(item.Id, "webpage", webpageTitle, Seconds: seconds,
                AssetId: RequireAsset(project, item.AssetId, "webpage").Id);
        }

        if (item.Kind is not ("announcement" or "birthday" or "event" or "employee"))
        {
            throw new ArgumentException("Choose announcement, birthday, event, employee, image, video, webpage, traffic, weather, weather-traffic, or room-calendar for each loop item.");
        }

        var title = item.Title?.Trim() ?? "";
        var template = item.AnnouncementTemplate switch
        {
            null or "" => null,
            "eltra" or "vanwees" => item.AnnouncementTemplate,
            "eltra-welcome" when item.Kind == "announcement" => item.AnnouncementTemplate,
            _ => throw new ArgumentException("Choose a supported announcement template.")
        };
        var background = string.IsNullOrEmpty(item.BackgroundAssetId) ? null : RequireAsset(project, item.BackgroundAssetId, "image").Id;
        var titleColor = ValidateTextColor(item.TitleColor, "Title");
        if (item.Kind == "birthday")
        {
            if (title.Length > 100) throw new ArgumentException("Use up to 100 characters for the birthday slide title.");
            var color = ValidateTextColor(item.BirthdayHighlightColor, "Birthday highlight") ?? "#dc4405";

            return new ProjectItem(item.Id, "birthday", title, Seconds: seconds, BackgroundAssetId: background,
                AnnouncementTemplate: template, Birthdays: ValidateBirthdays(item.Birthdays), BirthdayHighlightColor: color,
                BirthdayTextScale: ValidateTextScale(item.BirthdayTextScale, "Birthday"),
                BirthdayCentered: item.BirthdayCentered == true ? true : null,
                TitleColor: titleColor, BirthdayNameColor: ValidateTextColor(item.BirthdayNameColor, "Birthday entries"));
        }

        var message = item.Message?.Trim() ?? "";
        var messageColor = ValidateTextColor(item.MessageColor, "Message");
        if (item.Kind == "event")
        {
            title = Required(title, "Event title", 100);
            if (!DateOnly.TryParseExact(item.EventDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                throw new ArgumentException("Enter a valid event date in YYYY-MM-DD format.");
            }
            var time = string.IsNullOrEmpty(item.EventTime) ? null : item.EventTime;
            if (time is not null && !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                throw new ArgumentException("Enter a valid event time in HH:mm format.");
            }
            var location = item.EventLocation?.Trim();
            if (location?.Length > 120 || message.Length > 800)
            {
                throw new ArgumentException("Use up to 120 characters for the event location and 800 for the message.");
            }
            return new ProjectItem(item.Id, "event", title, message, seconds, BackgroundAssetId: background,
                AnnouncementTemplate: template, EventDate: item.EventDate, EventTime: time,
                EventLocation: string.IsNullOrEmpty(location) ? null : location,
                MessageScale: ValidateTextScale(item.MessageScale, "Event details", minimum: 90),
                TitleColor: titleColor, MessageColor: messageColor,
                EventDetailsColor: ValidateTextColor(item.EventDetailsColor, "Event date, time and location"));
        }
        if (item.Kind == "employee")
        {
            title = Required(title, "Employee name", 100);
            if (message.Length > 3000) throw new ArgumentException("Use up to 3000 characters for the employee story.");
            var side = item.EmployeePhotoSide switch
            {
                null or "" or "left" => null,
                "right" => "right",
                _ => throw new ArgumentException("Choose left or right for the employee photo.")
            };
            var position = item.EmployeePhotoPosition switch
            {
                null or "" or "center" => null,
                "top" or "bottom" => item.EmployeePhotoPosition,
                _ => throw new ArgumentException("Choose top, center, or bottom for the employee photo crop.")
            };
            return new ProjectItem(item.Id, "employee", title, message, seconds, BackgroundAssetId: background,
                AnnouncementTemplate: template, EmployeePhotoSide: side, EmployeePhotoPosition: position,
                EmployeeScroll: item.EmployeeScroll == false ? false : null,
                MessageScale: ValidateTextScale(item.MessageScale, "Employee story", minimum: 90),
                TitleColor: titleColor, MessageColor: messageColor);
        }
        if (title.Length > 100 || message.Length > 500 || (title.Length == 0 && message.Length == 0))
        {
            throw new ArgumentException("Enter an announcement title or message. Use up to 100 characters for the title and 500 for the message.");
        }

        var titlePosition = item.TitlePosition switch
        {
            null => null,
            "top-left" or "top-center" or "top-right"
                or "middle-left" or "middle-center" or "middle-right"
                or "bottom-left" or "bottom-center" or "bottom-right" => item.TitlePosition,
            _ => throw new ArgumentException("Choose a supported announcement title position.")
        };
        return new ProjectItem(item.Id, "announcement", title, message, seconds, BackgroundAssetId: background,
            AnnouncementTemplate: template, TitlePosition: titlePosition,
            TitleScale: ValidateTextScale(item.TitleScale, "Title"), MessageScale: ValidateTextScale(item.MessageScale, "Message"),
            HideAnnouncementLabel: item.HideAnnouncementLabel == (template == "eltra-welcome") ? null : item.HideAnnouncementLabel,
            TitleColor: titleColor, MessageColor: messageColor);
    }

    private static string? ValidateTextColor(string? color, string field)
    {
        if (color is not null && (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(char.IsAsciiHexDigit)))
            throw new ArgumentException($"{field} color must use #RRGGBB format.");
        return color;
    }

    private static int? ValidateTextScale(int? scale, string field, int minimum = 50)
    {
        if (scale < minimum || scale > 175) throw new ArgumentException($"{field} text size must be between {minimum}% and 175%.");
        return scale == 100 ? null : scale;
    }

    private static BirthdayEntry[] ValidateBirthdays(BirthdayEntry[]? entries)
    {
        if (entries is not { Length: >= 1 and <= 120 })
        {
            throw new ArgumentException("Enter between 1 and 120 birthdays.");
        }

        var monthCounts = new int[12];
        var birthdays = new BirthdayEntry[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            var name = Required(entry?.Name, $"Birthday {index + 1} name", 80);
            // Use a leap year to accept February 29 on a recurring birthday.
            if (!DateOnly.TryParseExact($"2000-{entry?.Date}", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
            {
                throw new ArgumentException($"Enter a valid birthday date for {name} in MM-DD format.");
            }
            if (++monthCounts[date.Month - 1] > 18)
            {
                throw new ArgumentException("Enter no more than 18 birthdays per month.");
            }
            birthdays[index] = new BirthdayEntry(name, date.ToString("MM-dd", CultureInfo.InvariantCulture));
        }

        return birthdays;
    }

    private static bool IsLocalSlide(string kind) => kind is "traffic" or "weather" or "weather-traffic";

    private string ProjectName(string? value, string? excludeId = null)
    {
        var name = Required(value, "Project name", 100);
        if (Projects.Saved.Any(project => project.Id != excludeId && string.Equals(project.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("A project with that name already exists.");
        }

        return name;
    }

    private MediaProject? FindProject(string id) => Projects.Saved.FirstOrDefault(project => project.Id == id);

    private void SaveProject(MediaProject project)
    {
        var saved = Projects.Saved.Select(existing => existing.Id == project.Id ? project : existing).ToArray();
        Commit(state with { Projects = Projects with { Saved = saved } });
    }

    private static ProjectAsset? FindAsset(MediaProject project, string? id) => project.Media.FirstOrDefault(asset => asset.Id == id);

    private static ProjectAsset RequireAsset(MediaProject project, string? id, string kind)
    {
        return FindAsset(project, id) is { } asset && asset.Kind == kind
            ? asset
            : throw new ArgumentException($"Choose a {kind} from this project's media library.");
    }

    private static PlaybackItem Playback(MediaProject project, ProjectItem item)
    {
        var asset = FindAsset(project, item.AssetId);
        var background = FindAsset(project, item.BackgroundAssetId);
        return new PlaybackItem(item.Kind, item.Title, item.Message, item.Seconds,
            item.Kind == "webpage" && item.WebsiteUrl is not null ? item.WebsiteUrl
                : asset is null ? null : AssetUrl(asset, "/api/player/media"), asset?.Name,
            background is null ? null : AssetUrl(background, "/api/player/media"), item.AnnouncementTemplate,
            item.Birthdays, item.BirthdayHighlightColor, item.TitlePosition, item.TitleScale, item.MessageScale,
            item.HideAnnouncementLabel, item.BirthdayTextScale, item.BirthdayCentered, item.EventDate, item.EventTime,
            item.EventLocation, item.EmployeePhotoSide, item.EmployeePhotoPosition, item.EmployeeScroll,
            item.TitleColor, item.MessageColor, item.EventDetailsColor, item.BirthdayNameColor, item.CalendarSourceId);
    }

    private static object ProjectDetail(MediaProject project) => new
    {
        project.Id, project.Name, project.Items,
        Media = project.Media.Select(asset => ProjectMediaView(project.Id, asset)).ToArray()
    };

    private static ProjectAssetView ProjectMediaView(string projectId, ProjectAsset asset) => new(asset.Id, asset.Kind, asset.Name,
        AssetUrl(asset, $"/api/controller/projects/{projectId}/media"));

    private static string AssetUrl(ProjectAsset asset, string path) => asset.Id == SampleAssetId ? "/sample.svg" : $"{path}/{asset.Id}";

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static ProjectAsset ImageAsset(Photo photo) => new(photo.Id, "image", photo.Name, photo.ContentType);

    private static async Task<Photo> ReadProjectPhoto(IFormFile file, string name, CancellationToken cancellationToken)
    {
        if (file.Length is < 1 or > Photo.MaxBytes) throw new ArgumentException("Choose an image up to 5 MiB or an MP4 up to 100 MiB.");
        var bytes = new byte[(int)file.Length];
        await using var stream = file.OpenReadStream();
        await stream.ReadExactlyAsync(bytes, cancellationToken);
        return Photo.FromBytes(bytes, name);
    }

    private string ProjectImagePath(string id) => Path.GetFullPath(Path.Combine(mediaDirectory, id + ".image"));

    private string ProjectWebpagePath(string id) => Path.GetFullPath(Path.Combine(mediaDirectory, id + ".html"));

    private static async Task<byte[]> ReadProjectWebpage(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length is < 1 or > 5 * 1024 * 1024)
            throw new ArgumentException("Choose a self-contained HTML page up to 5 MiB.");
        var bytes = new byte[(int)file.Length];
        await using var input = file.OpenReadStream();
        await input.ReadExactlyAsync(bytes, cancellationToken);
        try
        {
            if (string.IsNullOrWhiteSpace(new UTF8Encoding(false, true).GetString(bytes)))
                throw new ArgumentException("Choose an HTML page containing content.");
        }
        catch (DecoderFallbackException)
        {
            throw new ArgumentException("Save the HTML page as UTF-8 before uploading it.");
        }
        return bytes;
    }

    private void PersistProjectWebpage(string id, byte[] bytes) => PersistProjectFile(ProjectWebpagePath(id), bytes);

    private void PersistProjectImage(Photo photo) => PersistProjectFile(ProjectImagePath(photo.Id), photo.Bytes);

    private static void PersistProjectFile(string path, byte[] bytes)
    {
        if (File.Exists(path)) return;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryFile = path + ".tmp";
        try
        {
            using (var file = File.Create(temporaryFile))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }

            File.Move(temporaryFile, path);
        }
        finally
        {
            File.Delete(temporaryFile);
        }
    }

    private ProjectMediaFile? FindProjectMediaFile(ProjectAsset? asset)
    {
        if (asset is null || asset.Id == SampleAssetId) return null;

        var path = asset.Kind switch
        {
            "video" => VideoPath(asset.Id),
            "webpage" => ProjectWebpagePath(asset.Id),
            _ => ProjectImagePath(asset.Id)
        };
        return File.Exists(path) ? new ProjectMediaFile(path, asset.ContentType) : null;
    }
}

internal sealed record ProjectCreate(string? Name);
internal sealed record ProjectEdit(string? Name, ProjectItem?[]? Items);
internal enum ProjectDeletion { Deleted, Missing, Published }
internal sealed record ProjectItem(string Id, string Kind, string? Title = null, string? Message = null, int? Seconds = null,
    string? AssetId = null, string? BackgroundAssetId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnnouncementTemplate = null,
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WebsiteUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CalendarSourceId = null);
internal sealed record BirthdayEntry(string? Name, string? Date);
internal sealed record ProjectAsset(string Id, string Kind, string Name, string ContentType);
internal sealed record ProjectAssetView(string Id, string Kind, string Name, string Url);
internal sealed record ProjectMediaFile(string Path, string ContentType);
internal sealed record MediaProject(string Id, string Name, DateTimeOffset UpdatedAt, ProjectItem[] Items, ProjectAsset[] Media);
internal sealed record ProjectCatalog(MediaProject[] Saved, ProjectPublication? Active = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PlayerGroup[]? Groups = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScopedProjectPublication[]? ScopedPublications = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LatestPublicationVersion = null);
internal sealed record ProjectPublication(string ProjectId, string Name, PlaybackItem[] Items, ProjectAsset[] Media);
internal sealed record PlaybackItem(string Kind, string? Title = null, string? Message = null, int? Seconds = null,
    string? Url = null, string? Name = null, string? BackgroundUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnnouncementTemplate = null,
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
