using System.IO.Compression;
using System.Text.Json;

internal static class ControllerBackup
{
    public static byte[] Create(string dataDirectory, PlaylistStore store, MediaStorageSettings mediaStorage)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteJson(archive, "playlist.json", store.BackupState());
            WriteJson(archive, "media-storage.json", mediaStorage.BackupState());
            foreach (var name in new[] { "controller-settings.json", "devices.json", "feed-settings.json" })
            {
                var path = Path.Combine(dataDirectory, name);
                if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var entry = archive.CreateEntry(name).Open();
                source.CopyTo(entry);
            }
        }
        return output.ToArray();
    }

    private static void WriteJson<T>(ZipArchive archive, string name, T state)
    {
        using var entry = archive.CreateEntry(name).Open();
        JsonSerializer.Serialize(entry, state, JsonStateFile.Options);
    }
}
