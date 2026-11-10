internal sealed class DeviceRegistry
{
    private readonly object gate = new();
    private readonly string stateFile;
    private Dictionary<string, RegisteredDevice> devices;

    public DeviceRegistry(string dataDirectory)
    {
        stateFile = Path.Combine(dataDirectory, "devices.json");
        devices = File.Exists(stateFile)
            ? JsonStateFile.Read<Dictionary<string, RegisteredDevice>>(stateFile)
            : new Dictionary<string, RegisteredDevice>();
        foreach (var entry in devices.Where(entry => entry.Value.RotationDegrees is not (0 or 90)).ToArray())
        {
            devices[entry.Key] = entry.Value with { RotationDegrees = 0 };
        }
    }

    public RegisteredDevice[] Snapshot()
    {
        lock (gate)
        {
            return devices.Values.OrderBy(device => device.FriendlyName ?? device.MachineName,
                StringComparer.OrdinalIgnoreCase).ThenBy(device => device.DeviceId, StringComparer.Ordinal).ToArray();
        }
    }

    public void Register(DeviceRegistration registration, string? ipAddress)
    {
        var id = ValidateId(registration.DeviceId);
        var machineName = Required(registration.MachineName, "Machine name", 120);
        var operatingSystem = Required(registration.OperatingSystem, "Operating system", 200);
        lock (gate)
        {
            var device = devices.TryGetValue(id, out var existing)
                ? existing with { MachineName = machineName, OperatingSystem = operatingSystem }
                : new RegisteredDevice(id, machineName, operatingSystem, DateTimeOffset.UtcNow);
            if (device.IsTv) throw new ArgumentException("This player uses My TV pairing.");
            Save(WithConnection(device, ipAddress, registration.DisplayModel, registration.ActiveWidth,
                registration.ActiveHeight, registration.AgentVersion));
        }
    }

    public void RegisterTv(string id, string? ipAddress)
    {
        lock (gate)
        {
            if (!devices.ContainsKey(id))
            {
                Save(new RegisteredDevice(id, $"My TV ({id[^4..]})", "TV browser", DateTimeOffset.UtcNow,
                    IpAddress: ipAddress, IsTv: true));
            }
        }
    }

    public RegisteredDevice? Update(string deviceId, DeviceEdit edit)
    {
        var id = ValidateId(deviceId);
        var friendlyName = Optional(edit.FriendlyName, "Friendly name", 80);
        var country = Optional(edit.Country, "Country", 2)?.ToUpperInvariant();
        if (country is not null && (country.Length != 2 || !country.All(char.IsAsciiLetter)))
        {
            throw new ArgumentException("Enter a two-letter country code.");
        }

        var postalCode = Optional(edit.PostalCode, "Postal code", 24);
        var notes = Optional(edit.Notes, "Notes", 500, multiline: true);
        if (edit.RotationDegrees is not (null or 0 or 90))
        {
            throw new ArgumentException("Choose landscape or 90° clockwise.");
        }

        lock (gate)
        {
            if (!devices.TryGetValue(id, out var device)) return null;

            if (edit.Country is null) country = device.Country;
            if (edit.PostalCode is null) postalCode = device.PostalCode;
            var locationChanged = country != device.Country
                || !string.Equals(postalCode, device.PostalCode, StringComparison.OrdinalIgnoreCase);
            return Save(device with
            {
                FriendlyName = friendlyName, Country = country, PostalCode = postalCode, Notes = notes,
                RotationDegrees = edit.RotationDegrees ?? device.RotationDegrees,
                LocationRevision = device.LocationRevision + (locationChanged ? 1 : 0)
            });
        }
    }

    public RegisteredDevice? Find(string? deviceId, bool isTv = false)
    {
        if (string.IsNullOrEmpty(deviceId)) return null;

        lock (gate)
        {
            var device = devices.GetValueOrDefault(deviceId);
            return device?.IsTv == isTv ? device : null;
        }
    }

    public bool Remove(string deviceId)
    {
        var id = ValidateId(deviceId);
        lock (gate)
        {
            var updated = new Dictionary<string, RegisteredDevice>(devices);
            if (!updated.Remove(id)) return false;
            Commit(updated);
            return true;
        }
    }

    public bool CheckIn(PlayerCheckIn checkIn, string? ipAddress, bool isTv = false)
    {
        var id = ValidateId(checkIn.DeviceId);
        ValidateDimensions(checkIn.ScreenWidth, checkIn.ScreenHeight, "Screen");
        ValidateDimensions(checkIn.ViewportWidth, checkIn.ViewportHeight, "Viewport");
        if (checkIn.DevicePixelRatio is < 0.1 or > 16)
        {
            throw new ArgumentException("Device pixel ratio is out of range.");
        }

        lock (gate)
        {
            if (!devices.TryGetValue(id, out var device) || device.IsTv != isTv) return false;

            var connected = WithConnection(device, ipAddress, checkIn.DisplayModel, checkIn.ActiveWidth,
                checkIn.ActiveHeight, checkIn.AgentVersion);
            Save(connected with
            {
                Version = checkIn.Version,
                ScreenWidth = checkIn.ScreenWidth ?? device.ScreenWidth,
                ScreenHeight = checkIn.ScreenHeight ?? device.ScreenHeight,
                ViewportWidth = checkIn.ViewportWidth ?? device.ViewportWidth,
                ViewportHeight = checkIn.ViewportHeight ?? device.ViewportHeight,
                DevicePixelRatio = checkIn.DevicePixelRatio ?? device.DevicePixelRatio
            });
            return true;
        }
    }

    private static RegisteredDevice WithConnection(RegisteredDevice device, string? ipAddress,
        string? displayModel, int? activeWidth, int? activeHeight, string? agentVersion)
    {
        ValidateDimensions(activeWidth, activeHeight, "Active display");
        agentVersion = Optional(agentVersion, "Agent version", 32);
        if (agentVersion is not null && (!Version.TryParse(agentVersion, out var version) || version.Build < 0 || version.Revision >= 0))
        {
            throw new ArgumentException("Agent version must use major.minor.patch.");
        }

        return device with
        {
            LastSeenAt = DateTimeOffset.UtcNow,
            IpAddress = ipAddress ?? device.IpAddress,
            AgentVersion = agentVersion ?? device.AgentVersion,
            DisplayModel = Optional(displayModel, "Display model", 120) ?? device.DisplayModel,
            ActiveWidth = activeWidth ?? device.ActiveWidth,
            ActiveHeight = activeHeight ?? device.ActiveHeight
        };
    }

    private RegisteredDevice Save(RegisteredDevice device)
    {
        var updated = new Dictionary<string, RegisteredDevice>(devices) { [device.DeviceId] = device };
        Commit(updated);
        return device;
    }

    private void Commit(Dictionary<string, RegisteredDevice> updated)
    {
        JsonStateFile.Write(stateFile, updated);
        devices = updated;
    }

    private static string ValidateId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 100 || !char.IsAsciiLetterOrDigit(id[0])
            || !id.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'))
        {
            throw new ArgumentException("A valid device ID is required.");
        }

        return id;
    }

    private static void ValidateDimensions(int? width, int? height, string field)
    {
        if (width.HasValue != height.HasValue || width is < 1 or > 32768 || height is < 1 or > 32768)
        {
            throw new ArgumentException($"{field} dimensions must include width and height between 1 and 32768 pixels.");
        }
    }

    private static string Required(string? value, string field, int maxLength) =>
        Optional(value, field, maxLength) ?? throw new ArgumentException($"{field} is required.");

    private static string? Optional(string? value, string field, int maxLength, bool multiline = false)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        if (trimmed.Length > maxLength || trimmed.Any(character => char.IsControl(character)
            && (!multiline || character is not ('\n' or '\r' or '\t'))))
        {
            throw new ArgumentException($"Enter a valid {field.ToLowerInvariant()} of up to {maxLength} characters.");
        }

        return trimmed;
    }
}

internal sealed record DeviceRegistration(string? DeviceId, string? MachineName, string? OperatingSystem,
    string? DisplayModel = null, int? ActiveWidth = null, int? ActiveHeight = null, string? AgentVersion = null);
internal sealed record DeviceEdit(string? FriendlyName, string? Country, string? PostalCode, string? Notes,
    int? RotationDegrees = null);
internal sealed record PlayerCheckIn(int Version, string? DeviceId, int? ScreenWidth, int? ScreenHeight,
    int? ViewportWidth, int? ViewportHeight, double? DevicePixelRatio, string? DisplayModel = null,
    int? ActiveWidth = null, int? ActiveHeight = null, string? AgentVersion = null);
internal sealed record RegisteredDevice(string DeviceId, string MachineName, string OperatingSystem, DateTimeOffset LastSeenAt,
    string? FriendlyName = null, string? Country = null, string? PostalCode = null, string? Notes = null, int? Version = null,
    int? ScreenWidth = null, int? ScreenHeight = null, int? ViewportWidth = null, int? ViewportHeight = null,
    double? DevicePixelRatio = null, string? IpAddress = null, string? DisplayModel = null,
    int? ActiveWidth = null, int? ActiveHeight = null, int RotationDegrees = 0, long LocationRevision = 0,
    string? AgentVersion = null, bool IsTv = false);
