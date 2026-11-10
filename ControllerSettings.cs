using System.Net;
using System.Net.Sockets;

internal sealed class ControllerSettings
{
    private readonly object gate = new();
    private readonly string stateFile;
    private ControllerAddressEdit state;

    public ControllerSettings(string dataDirectory)
    {
        stateFile = Path.Combine(dataDirectory, "controller-settings.json");
        state = File.Exists(stateFile) ? JsonStateFile.Read<ControllerAddressEdit>(stateFile) : new(null);
    }

    public ControllerAddressEdit Read()
    {
        lock (gate)
        {
            return state;
        }
    }

    public ControllerAddressEdit Update(ControllerAddressEdit edit, HttpRequest request)
    {
        var updated = new ControllerAddressEdit(NormalizeAddress(edit.Address, request));
        lock (gate)
        {
            JsonStateFile.Write(stateFile, updated);
            state = updated;
            return updated;
        }
    }

    private static string? NormalizeAddress(string? address, HttpRequest request)
    {
        var input = address?.Trim();
        if (string.IsNullOrEmpty(input)) return null;

        if (IPAddress.TryParse(input, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6
            && !input.StartsWith('['))
        {
            input = $"[{input}]";
        }

        var hasScheme = input.Contains("://", StringComparison.Ordinal);
        var url = hasScheme ? input : $"{request.Scheme}://{input}";
        var authority = url[(url.IndexOf("://", StringComparison.Ordinal) + 3)..].TrimEnd('/');
        if (input.Length > 300 || input.Any(char.IsWhiteSpace) || authority.EndsWith(':')
            || authority.IndexOfAny(['/', '\\', '@', '?', '#', '%']) >= 0
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.Port == 0 || !IsControllerHost(uri))
        {
            throw new ArgumentException("Enter a fully qualified DNS name, an IP address, or an HTTP(S) address without a path.");
        }

        var port = !hasScheme && HostString.FromUriComponent(authority).Port is null
            ? request.Host.Port ?? -1
            : uri.Port;
        return new UriBuilder(uri.Scheme, uri.IdnHost, port).Uri.GetLeftPart(UriPartial.Authority);
    }

    private static bool IsControllerHost(Uri address)
    {
        if (address.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6) return true;
        var labels = address.IdnHost.TrimEnd('.').Split('.');
        return address.HostNameType == UriHostNameType.Dns && labels.Length >= 2 && labels.All(label =>
            label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-'
            && label.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'));
    }
}

internal sealed record ControllerAddressEdit(string? Address);
