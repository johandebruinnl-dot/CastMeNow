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
                PublishedVersion = state.Published.Version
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

    public async Task<ProjectAssetView?> UploadProjectAsset(string id, IFormFile file, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (FindProject(id) is null) return null;
        }

        var name = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
        var isVideo = name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
        using var staged = isVideo ? await StageVideo(file, cancellationToken) : null;
        var image = isVideo ? null : await ReadProjectPhoto(file, name, cancellationToken);
        var asset = staged is not null
            ? new ProjectAsset(staged.Video.Id, "video", staged.Video.Name, "video/mp4")
            : ImageAsset(image!);

        lock (gate)
        {
            var project = FindProject(id)!;
            if (staged is not null) PersistVideo(staged);
            else PersistProjectImage(image!);

            var existing = FindAsset(project, asset.Id);
            if (existing is not null) return ProjectMediaView(id, existing);

            SaveProject(project with { Media = [.. project.Media, asset], UpdatedAt = DateTimeOffset.UtcNow });
            return ProjectMediaView(id, asset);
        }
    }

    public object? PublishProject(string id)
    {
        lock (gate)
        {
            var project = FindProject(id);
            if (project is null) return null;
            if (project.Items.Length == 0) throw new ArgumentException("Add at least one item to the loop before publishing.");

            var assetIds = project.Items.SelectMany(item => new[] { item.AssetId, item.BackgroundAssetId }).ToHashSet();
            var media = project.Media.Where(asset => assetIds.Contains(asset.Id)).ToArray();
            var missing = media.FirstOrDefault(asset => asset.Id != SampleAssetId && FindProjectMediaFile(asset) is null);
            if (missing is not null) throw new ArgumentException($"Upload {missing.Name} again before publishing.");

            var active = new ProjectPublication(id, project.Name, project.Items.Select(item => Playback(project, item)).ToArray(), media);
            var published = state.Published with { Version = state.Published.Version + 1, PublishedAt = DateTimeOffset.UtcNow };
            Commit(state with { Published = published, Projects = Projects with { Active = active } });
            return new { published.Version, ProjectId = id };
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
            return FindProjectMediaFile(Projects.Active?.Media.FirstOrDefault(asset => asset.Id == assetId));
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

        var seconds = item.Seconds ?? (IsLocalSlide(item.Kind) ? LocalSlideSeconds : DefaultSeconds);
        if (seconds is < 2 or > 60) throw new ArgumentException("Slide duration must be between 2 and 60 seconds.");
        if (IsLocalSlide(item.Kind)) return new ProjectItem(item.Id, item.Kind, Seconds: seconds);

        if (item.Kind == "image")
        {
            return new ProjectItem(item.Id, "image", Seconds: seconds, AssetId: RequireAsset(project, item.AssetId, "image").Id);
        }

        if (item.Kind != "announcement") throw new ArgumentException("Choose announcement, image, video, traffic, or weather for each loop item.");
        var title = item.Title?.Trim() ?? "";
        var message = item.Message?.Trim() ?? "";
        if (title.Length > 100 || message.Length > 500 || (title.Length == 0 && message.Length == 0))
        {
            throw new ArgumentException("Enter an announcement title or message. Use up to 100 characters for the title and 500 for the message.");
        }

        var template = item.AnnouncementTemplate switch
        {
            null or "" => null,
            "eltra" or "vanwees" => item.AnnouncementTemplate,
            _ => throw new ArgumentException("Choose a supported announcement template.")
        };
        var background = string.IsNullOrEmpty(item.BackgroundAssetId) ? null : RequireAsset(project, item.BackgroundAssetId, "image").Id;
        return new ProjectItem(item.Id, "announcement", title, message, seconds, BackgroundAssetId: background,
            AnnouncementTemplate: template);
    }

    private static bool IsLocalSlide(string kind) => kind is "traffic" or "weather";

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
            asset is null ? null : AssetUrl(asset, "/api/player/media"), asset?.Name,
            background is null ? null : AssetUrl(background, "/api/player/media"), item.AnnouncementTemplate);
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

    private void PersistProjectImage(Photo photo)
    {
        var path = ProjectImagePath(photo.Id);
        if (File.Exists(path)) return;

        Directory.CreateDirectory(mediaDirectory);
        var temporaryFile = path + ".tmp";
        try
        {
            using (var file = File.Create(temporaryFile))
            {
                file.Write(photo.Bytes);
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

        var path = asset.Kind == "video" ? VideoPath(asset.Id) : ProjectImagePath(asset.Id);
        return File.Exists(path) ? new ProjectMediaFile(path, asset.ContentType) : null;
    }
}

internal sealed record ProjectCreate(string? Name);
internal sealed record ProjectEdit(string? Name, ProjectItem?[]? Items);
internal sealed record ProjectItem(string Id, string Kind, string? Title = null, string? Message = null, int? Seconds = null,
    string? AssetId = null, string? BackgroundAssetId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnnouncementTemplate = null);
internal sealed record ProjectAsset(string Id, string Kind, string Name, string ContentType);
internal sealed record ProjectAssetView(string Id, string Kind, string Name, string Url);
internal sealed record ProjectMediaFile(string Path, string ContentType);
internal sealed record MediaProject(string Id, string Name, DateTimeOffset UpdatedAt, ProjectItem[] Items, ProjectAsset[] Media);
internal sealed record ProjectCatalog(MediaProject[] Saved, ProjectPublication? Active = null);
internal sealed record ProjectPublication(string ProjectId, string Name, PlaybackItem[] Items, ProjectAsset[] Media);
internal sealed record PlaybackItem(string Kind, string? Title = null, string? Message = null, int? Seconds = null,
    string? Url = null, string? Name = null, string? BackgroundUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnnouncementTemplate = null);
