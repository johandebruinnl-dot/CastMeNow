internal sealed partial class PlaylistStore
{
    private PlayerGroup[] PlayerGroups => Projects.Groups ?? [];
    private ScopedProjectPublication[] ScopedPublications => Projects.ScopedPublications ?? [];
    private int LatestPublicationVersion => Math.Max(state.Published.Version, Projects.LatestPublicationVersion ?? 0);

    public PlayerGroup[] GetPlayerGroups()
    {
        lock (gate)
        {
            return PlayerGroups.OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public PlayerGroup CreatePlayerGroup(string? name)
    {
        lock (gate)
        {
            var group = new PlayerGroup(NewId(), GroupName(name), []);
            Commit(state with { Projects = Projects with { Groups = [.. PlayerGroups, group] } });
            return group;
        }
    }

    public PlayerGroup? RenamePlayerGroup(string id, string? name)
    {
        lock (gate)
        {
            if (FindGroup(id) is not { } group) return null;
            var renamed = group with { Name = GroupName(name, id) };
            if (renamed == group) return group;

            var groups = PlayerGroups.Select(existing => existing.Id == id ? renamed : existing).ToArray();
            Commit(state with { Projects = Projects with { Groups = groups } });
            return renamed;
        }
    }

    public bool DeletePlayerGroup(string id)
    {
        lock (gate)
        {
            if (FindGroup(id) is null) return false;

            var groups = PlayerGroups.Where(group => group.Id != id).ToArray();
            var publications = ScopedPublications.Where(published => published.TargetType != "group" || published.TargetId != id).ToArray();
            Commit(state with { Projects = Projects with { Groups = groups, ScopedPublications = publications } });
            return true;
        }
    }

    public bool AssignPlayerGroup(string deviceId, string? groupId)
    {
        lock (gate)
        {
            if (groupId is not null && FindGroup(groupId) is null) return false;
            if (GroupForDevice(deviceId)?.Id == groupId) return true;

            var groups = PlayerGroups.Select(group => group.Id == groupId
                ? group with { DeviceIds = [.. group.DeviceIds, deviceId] }
                : WithoutDevice(group, deviceId)).ToArray();
            Commit(state with { Projects = Projects with { Groups = groups } });
            return true;
        }
    }

    public void RemovePlayerTarget(string deviceId)
    {
        lock (gate)
        {
            var groups = PlayerGroups.Select(group => WithoutDevice(group, deviceId)).ToArray();
            var publications = ScopedPublications.Where(published => published.TargetType != "device" || published.TargetId != deviceId).ToArray();
            if (publications.Length == ScopedPublications.Length && groups.SequenceEqual(PlayerGroups)) return;

            Commit(state with { Projects = Projects with { Groups = groups, ScopedPublications = publications } });
        }
    }

    public int GetEffectivePublicationVersion(string? deviceId = null)
    {
        lock (gate)
        {
            return PublicationForDevice(deviceId)?.Version ?? state.Published.Version;
        }
    }

    private PlayerGroup? FindGroup(string id) => PlayerGroups.FirstOrDefault(group => group.Id == id);

    private PlayerGroup? GroupForDevice(string deviceId) =>
        PlayerGroups.FirstOrDefault(group => group.DeviceIds.Contains(deviceId));

    private static PlayerGroup WithoutDevice(PlayerGroup group, string deviceId) => group.DeviceIds.Contains(deviceId)
        ? group with { DeviceIds = group.DeviceIds.Where(id => id != deviceId).ToArray() }
        : group;

    private string GroupName(string? value, string? excludeId = null)
    {
        var name = Required(value, "Group name", 80);
        if (PlayerGroups.Any(group => group.Id != excludeId && string.Equals(group.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("A player group with that name already exists.");

        return name;
    }

    private ScopedProjectPublication? PublicationForDevice(string? deviceId)
    {
        if (deviceId is null) return null;

        var groupId = GroupForDevice(deviceId)?.Id;
        return ScopedPublications.Where(published => published.TargetType switch
        {
            "device" => published.TargetId == deviceId,
            "group" => published.TargetId == groupId,
            _ => false
        }).MaxBy(published => published.Version);
    }

    private (string Type, string? Id) ValidatePublishTarget(PublishTarget? target)
    {
        var type = target?.TargetType ?? "all";
        var id = target?.TargetId;
        if (type == "all" && string.IsNullOrEmpty(id)) return (type, null);
        if (type is not ("group" or "device") || string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Choose all devices, a registered player, or a player group.");
        if (type == "group" && FindGroup(id) is null)
            throw new ArgumentException("Player group not found.");

        return (type, id);
    }

    private int NextPublicationVersion() => checked(LatestPublicationVersion + 1);

    private ProjectCatalog CatalogForGlobalPublication(ProjectPublication? active) =>
        Projects with { Active = active, ScopedPublications = null, LatestPublicationVersion = null };
}

internal sealed record PlayerGroup(string Id, string Name, string[] DeviceIds);
internal sealed record PublishTarget(string? TargetType, string? TargetId);
internal sealed record ScopedProjectPublication(string TargetType, string TargetId, int Version, ProjectPublication Publication);
