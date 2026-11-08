using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal sealed class NdwVildLookup(string directory)
{
    private const int MaxNamedAnchorOffsetMeters = 1000;
    private static readonly XNamespace Location = "http://datex2.eu/schema/3/locationReferencing";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    private static readonly Regex TableName = new(@"^VILD(6\.\d{1,3}\.[A-Z])\.dbf$", RegexOptions.CultureInvariant);
    private static readonly Regex RouteNumber = new(@"^[AN][1-9][0-9]{0,3}$", RegexOptions.CultureInvariant);
    private static readonly string[] RequiredFields = ["LOC_NR", "LOC_TYPE", "ROADNUMBER", "HSTART_POS", "HSTART_NEG", "HEND_POS", "HEND_NEG", "HECTO_CHAR", "HECTO_DIR"];
    private readonly Lazy<Dictionary<string, Dictionary<int, ReferencePoint>>> tables = new(() => LoadTables(directory));

    public (string? Road, double? KilometerMarker, string? LocationDetail) Resolve(XElement location, bool dutch = false)
    {
        string? road = null;
        double? marker = null;
        string? detail = null;
        foreach (var reference in location.Descendants().Where(item => item.Name == Location + "alertCPoint"
            || item.Name == Location + "alertCLinear"))
        {
            var candidate = ResolveReference(reference, dutch);
            if (candidate.Road is null || (road is not null && candidate.Road != road)) return default;
            marker = road is null || marker == candidate.KilometerMarker ? candidate.KilometerMarker : null;
            detail = road is null || detail == candidate.LocationDetail ? candidate.LocationDetail : null;
            road = candidate.Road;
        }
        return (road, marker, detail);
    }

    private (string? Road, double? KilometerMarker, string? LocationDetail) ResolveReference(XElement reference, bool dutch)
    {
        if ((string?)reference.Element(Location + "alertCLocationCountryCode") != "8") return default;
        var tableId = $"{(string?)reference.Element(Location + "alertCLocationTableNumber")}.{(string?)reference.Element(Location + "alertCLocationTableVersion")}";
        if (!tables.Value.TryGetValue(tableId, out var table)) return default;

        var type = ((string?)reference.Attribute(Xsi + "type"))?.Split(':')[^1];
        if (type is not ("AlertCMethod2Point" or "AlertCMethod4Point" or "AlertCMethod2Linear" or "AlertCMethod4Linear"))
            return default;

        var hasOffset = type.StartsWith("AlertCMethod4", StringComparison.Ordinal);
        var method = hasOffset ? "alertCMethod4" : "alertCMethod2";
        var primary = reference.Element(Location + $"{method}PrimaryPointLocation");
        if (FindPoint(primary, table) is not { } point) return default;

        var offset = ReadOffset(primary);
        var near = dutch ? "bij" : "near";
        var nearbyName = !hasOffset || offset is >= 0 and <= MaxNamedAnchorOffsetMeters ? point.Name : null;
        if (type.EndsWith("Linear", StringComparison.Ordinal))
        {
            var secondary = reference.Element(Location + $"{method}SecondaryPointLocation");
            if (FindPoint(secondary, table) is not { } other || other.Road != point.Road) return default;
            var otherOffset = ReadOffset(secondary);
            var otherName = !hasOffset || otherOffset is >= 0 and <= MaxNamedAnchorOffsetMeters ? other.Name : null;
            if (nearbyName is null || otherName is null) return (point.Road, null, null);
            var stretch = nearbyName == otherName ? $"{near} {nearbyName}"
                : dutch ? $"tussen {otherName} en {nearbyName}" : $"between {otherName} and {nearbyName}";
            return (point.Road, null, stretch);
        }

        // A nearby downstream VILD reference is an approximate marker for a method 4 point.
        // Method 2 omits the offset, so only use a location with one unambiguous anchor.
        var direction = (string?)reference.Element(Location + "alertCDirection")?.Element(Location + "alertCDirectionCoded");
        var anchor = direction switch
        {
            "positive" when type == "AlertCMethod4Point" && offset is >= 0 and <= 25 => point.PositiveStart,
            "negative" when type == "AlertCMethod4Point" && offset is >= 0 and <= 25 => point.NegativeStart,
            "positive" when type == "AlertCMethod2Point" && point.PositiveStart == point.PositiveEnd => point.PositiveStart,
            "negative" when type == "AlertCMethod2Point" && point.NegativeStart == point.NegativeEnd => point.NegativeStart,
            _ => null
        };
        return (point.Road, anchor is >= 0 ? anchor.Value / 10.0 : null,
            nearbyName is null ? null : $"{near} {nearbyName}");
    }

    private static int? ReadOffset(XElement? value) =>
        ParseInt((string?)value?.Element(Location + "offsetDistance")?.Element(Location + "offsetDistance"));

    private static ReferencePoint? FindPoint(XElement? value, Dictionary<int, ReferencePoint> table) =>
        ParseInt((string?)value?.Element(Location + "alertCLocation")?.Element(Location + "specificLocation")) is { } code
        && table.TryGetValue(code, out var point) ? point : null;

    private static Dictionary<string, Dictionary<int, ReferencePoint>> LoadTables(string directory)
    {
        var result = new Dictionary<string, Dictionary<int, ReferencePoint>>(StringComparer.Ordinal);
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, "VILD6.*.dbf").Take(16))
            {
                var match = TableName.Match(Path.GetFileName(path));
                if (match.Success && ReadTable(path) is { } table) result.Add(match.Groups[1].Value, table);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The published locations remain usable without the optional local reference data.
        }
        return result;
    }

    private static Dictionary<int, ReferencePoint>? ReadTable(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[32];
            stream.ReadExactly(header);
            var recordCount = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            var headerLength = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]);
            var recordLength = BinaryPrimitives.ReadUInt16LittleEndian(header[10..]);
            if (header[0] != 3 || headerLength < 33 || (headerLength - 33) % 32 != 0
                || stream.Length > 8 * 1024 * 1024 || headerLength + recordCount * (long)recordLength > stream.Length)
                return null;

            var fields = new Dictionary<string, (int Start, int Length)>(StringComparer.Ordinal);
            Span<byte> field = stackalloc byte[32];
            var start = 1;
            while (stream.Position < headerLength - 1)
            {
                stream.ReadExactly(field);
                var name = Encoding.ASCII.GetString(field[..11]).TrimEnd('\0');
                var length = field[16];
                if (length == 0 || start + length > recordLength || !fields.TryAdd(name, (start, length))) return null;
                start += length;
            }
            if (stream.ReadByte() != 0x0D || !RequiredFields.All(fields.ContainsKey)) return null;

            var points = new Dictionary<int, ReferencePoint>();
            var row = new byte[recordLength];
            for (var index = 0; index < recordCount; index++)
            {
                stream.ReadExactly(row);
                var type = Read("LOC_TYPE");
                if (row[0] != 0x20 || !type.StartsWith('P') || ParseInt(Read("LOC_NR")) is not { } code)
                    continue;
                var road = Read("ROADNUMBER");
                if (!RouteNumber.IsMatch(road)) continue;
                var name = Read("FIRST_NAME");
                var namedAnchor = type is "P1.1" or "P1.2" or "P1.3" or "P1.9" or "P1.11" or "P1.12"
                    or "P3.1" or "P3.2" or "P3.40"
                    && name.Length is > 0 and <= 40 && !name.Any(char.IsControl)
                    && !string.Equals(name, Read("LOC_DES"), StringComparison.OrdinalIgnoreCase) ? name : null;
                var hasMarkers = Read("HECTO_CHAR").Length == 0 && Read("HECTO_DIR") is "1" or "-1";
                var point = hasMarkers
                    ? new ReferencePoint(road, namedAnchor, ParseInt(Read("HSTART_POS")), ParseInt(Read("HEND_POS")),
                        ParseInt(Read("HSTART_NEG")), ParseInt(Read("HEND_NEG")))
                    : new ReferencePoint(road, namedAnchor, null, null, null, null);
                if (!points.TryAdd(code, point)) return null;
            }
            return points;

            string Read(string fieldName)
            {
                return fields.TryGetValue(fieldName, out var field)
                    ? Encoding.Latin1.GetString(row, field.Start, field.Length).Trim() : "";
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? ParseInt(string? value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
        ? result : null;

    private sealed record ReferencePoint(string Road, string? Name, int? PositiveStart, int? PositiveEnd,
        int? NegativeStart, int? NegativeEnd);
}
