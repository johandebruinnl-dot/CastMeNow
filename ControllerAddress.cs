using System.Net;
using System.Net.Sockets;

namespace CastMeNow;

internal static class ControllerAddress
{
    internal static string? Normalize(string? address, string scheme, int? defaultPort)
    {
        var input = address?.Trim();
        if (string.IsNullOrEmpty(input)) return null;

        if (IPAddress.TryParse(input, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6
            && !input.StartsWith('['))
        {
            input = $"[{input}]";
        }

        var hasScheme = input.Contains("://", StringComparison.Ordinal);
        var url = hasScheme ? input : $"{scheme}://{input}";
        var authority = url[(url.IndexOf("://", StringComparison.Ordinal) + 3)..].TrimEnd('/');
        if (input.Length > 300 || input.Any(char.IsWhiteSpace) || authority.EndsWith(':')
            || authority.IndexOfAny(['/', '\\', '@', '?', '#', '%']) >= 0
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.Port == 0 || !IsControllerHost(uri))
        {
            throw new ArgumentException("Enter a fully qualified DNS name, an IP address, or an HTTP(S) address without a path.");
        }

        var hasPort = authority.LastIndexOf(':') > authority.LastIndexOf(']');
        var port = !hasScheme && !hasPort ? defaultPort ?? -1 : uri.Port;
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
