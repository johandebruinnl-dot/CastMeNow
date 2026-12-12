using System.Security.Cryptography;

internal sealed class MediaStorageSettings
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private readonly object gate = new();
    private readonly string dataDirectory;
    private readonly string defaultPath;
    private readonly string? webRoot;
    private readonly string stateFile;
    private MediaStorageState state;

    public MediaStorageSettings(string dataDirectory, string? webRoot)
    {
        this.dataDirectory = Path.GetFullPath(dataDirectory);
        this.webRoot = webRoot is null ? null : Path.GetFullPath(webRoot);
        defaultPath = Path.Combine(this.dataDirectory, "media");
        stateFile = Path.Combine(this.dataDirectory, "media-storage.json");
        Directory.CreateDirectory(this.dataDirectory);
        state = File.Exists(stateFile) ? JsonStateFile.Read<MediaStorageState>(stateFile) : new(null, null);
    }

    private string CurrentPath => state.Path ?? defaultPath;

    public string Open(ILogger logger)
    {
        var current = CurrentPath;
        if (state.PendingPath is null)
        {
            if (state.Path is null) Directory.CreateDirectory(current);
            return current;
        }

        try
        {
            var target = ValidatePath(state.PendingPath, current);
            if (!string.Equals(current, target, PathComparison)) CopyMedia(current, target);
            Save(new(string.Equals(target, defaultPath, PathComparison) ? null : target, null));
            return target;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            logger.LogError(exception, "Could not move media to {PendingPath}. Continuing to use {CurrentPath}.", state.PendingPath, current);
            return current;
        }
    }

    public MediaStorageView Read()
    {
        lock (gate) return new(CurrentPath, state.PendingPath);
    }

    public MediaStorageState BackupState()
    {
        lock (gate) return state;
    }

    public MediaStorageView Schedule(string? path)
    {
        lock (gate)
        {
            var current = CurrentPath;
            var target = ValidatePath(string.IsNullOrWhiteSpace(path) ? defaultPath : path.Trim(), current);
            var pending = string.Equals(current, target, PathComparison) ? null : target;
            if (pending is not null)
            {
                PrepareDirectory(pending);
                var probePath = Path.Combine(pending, $".castmenow-{Guid.NewGuid():N}.probe");
                using var probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                    FileOptions.DeleteOnClose);
            }
            Save(state with { PendingPath = pending });
            return new(current, pending);
        }
    }

    private void Save(MediaStorageState updated)
    {
        JsonStateFile.Write(stateFile, updated);
        state = updated;
    }

    private string ValidatePath(string input, string current)
    {
        if (!Path.IsPathFullyQualified(input)) throw new ArgumentException("Enter an absolute path on a local drive.");
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
        var root = Path.GetPathRoot(path)!;
        if (string.Equals(path, root, PathComparison)) throw new ArgumentException("Choose a dedicated media folder.");
        if (OperatingSystem.IsWindows() && (root.Length != 3 || root[1] != ':'
            || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram)
            || path[root.Length..].Split(Path.DirectorySeparatorChar).Any(part =>
                part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)))
        {
            throw new ArgumentException("Choose a folder on a local drive.");
        }
        if (Contains(path, dataDirectory) || (webRoot is not null && Contains(webRoot, path)))
        {
            throw new ArgumentException("Choose a dedicated media folder outside the controller web and configuration folders.");
        }
        if (!string.Equals(path, defaultPath, PathComparison) && (Contains(path, defaultPath) || Contains(defaultPath, path)))
        {
            throw new ArgumentException("Choose the default media folder or a separate folder outside it.");
        }
        if (!string.Equals(path, current, PathComparison) && (Contains(path, current) || Contains(current, path)))
        {
            throw new ArgumentException("Choose a media folder separate from the current media folder.");
        }
        return path;
    }

    private static bool Contains(string folder, string path)
    {
        var relative = Path.GetRelativePath(folder, path);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static void PrepareDirectory(string path)
    {
        CheckDirectory(path);
        Directory.CreateDirectory(path);
        CheckDirectory(path);
    }

    private static void CheckDirectory(string path)
    {
        for (DirectoryInfo? directory = new(path); directory is not null; directory = directory.Parent)
        {
            if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Choose a media path without symbolic links or junctions.");
            }
        }
    }

    private static void CopyMedia(string source, string destination)
    {
        PrepareDirectory(destination);
        foreach (var file in new DirectoryInfo(source).EnumerateFiles())
        {
            if (file.Extension is not (".image" or ".mp4" or ".html")) continue;
            var id = Path.GetFileNameWithoutExtension(file.Name);
            if (file.Extension == ".html" && id.StartsWith("html-", StringComparison.Ordinal)) id = id[5..];
            if (id.Length != 64 || !id.All(char.IsAsciiHexDigit)) continue;
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("A source media file is a symbolic link.");

            var target = Path.Combine(destination, file.Name);
            if (File.Exists(target))
            {
                if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0 || file.Length != new FileInfo(target).Length
                    || !Hash(file.FullName).SequenceEqual(Hash(target)))
                {
                    throw new IOException($"The destination already has different media named {file.Name}.");
                }
                continue;
            }

            var temporaryFile = Path.Combine(destination, $".castmenow-{Guid.NewGuid():N}.copying");
            try
            {
                using (var input = File.OpenRead(file.FullName))
                using (var output = new FileStream(temporaryFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                    output.Flush(flushToDisk: true);
                }
                File.Move(temporaryFile, target);
            }
            finally
            {
                if (File.Exists(temporaryFile)) File.Delete(temporaryFile);
            }
        }
    }

    private static byte[] Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }
}

internal sealed record MediaStorageEdit(string? Path);
internal sealed record MediaStorageState(string? Path, string? PendingPath);
internal sealed record MediaStorageView(string Path, string? PendingPath);
