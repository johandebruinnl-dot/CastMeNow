using System.Text.Json;

internal static class JsonStateFile
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static T Read<T>(string path)
    {
        using var file = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(file, Options)
            ?? throw new InvalidDataException($"The state file {Path.GetFileName(path)} is empty.");
    }

    public static void Write<T>(string path, T value)
    {
        var temporaryFile = path + ".tmp";
        try
        {
            using (var file = File.Create(temporaryFile))
            {
                JsonSerializer.Serialize(file, value, Options);
                file.Flush(flushToDisk: true);
            }

            File.Move(temporaryFile, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryFile);
        }
    }
}
