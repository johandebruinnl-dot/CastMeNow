using CastMeNow;

internal sealed class ControllerSettings
{
    private readonly object gate = new();
    private readonly string stateFile;
    private ControllerSettingsState state;

    public ControllerSettings(string dataDirectory)
    {
        stateFile = Path.Combine(dataDirectory, "controller-settings.json");
        state = File.Exists(stateFile) ? JsonStateFile.Read<ControllerSettingsState>(stateFile) : new(null);
        state = state with { DefaultLanguage = SupportedLanguage(state.DefaultLanguage) ?? "en" };
    }

    public ControllerSettingsState Read()
    {
        lock (gate)
        {
            return state;
        }
    }

    public ControllerSettingsState Update(ControllerAddressEdit edit, HttpRequest request)
    {
        var address = ControllerAddress.Normalize(edit.Address, request.Scheme, request.Host.Port);
        lock (gate)
        {
            return Save(state with { Address = address });
        }
    }

    public ControllerSettingsState UpdateLanguage(ControllerLanguageEdit edit)
    {
        var language = SupportedLanguage(edit.DefaultLanguage)
            ?? throw new ArgumentException("Choose English or Dutch as the default player language.");
        lock (gate)
        {
            return Save(state with { DefaultLanguage = language });
        }
    }

    private static string? SupportedLanguage(string? language) => language?.Trim().ToLowerInvariant() switch
    {
        "en" => "en",
        "nl" => "nl",
        _ => null
    };

    private ControllerSettingsState Save(ControllerSettingsState updated)
    {
        JsonStateFile.Write(stateFile, updated);
        state = updated;
        return updated;
    }
}

internal sealed record ControllerSettingsState(string? Address, string DefaultLanguage = "en");
internal sealed record ControllerAddressEdit(string? Address);
internal sealed record ControllerLanguageEdit(string? DefaultLanguage);
