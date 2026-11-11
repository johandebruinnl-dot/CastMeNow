internal readonly record struct NwbCoordinate(double Latitude, double Longitude);

internal sealed record NwbRoadSection(long Id, string? StreetName, string? RoadNumber, string? Carriageway,
    NwbCoordinate[][] Paths, long? StartJunction = null, long? EndJunction = null, string? ParallelPosition = null,
    string? HectoLetter = null, DateOnly? BeginDate = null, double? StartKilometer = null, double? EndKilometer = null);

internal sealed record NwbRoadMatch(string Label, IReadOnlyList<long> SectionIds,
    double? EstimatedFromKm = null, double? EstimatedToKm = null);

internal static class NwbRoadMatcher
{
    private const double MinLength = 20;
    private const double MaxLength = 1_000;
    private const double SampleSpacing = 5;
    private const double MaxGap = 10;
    private const double MaxMeanGap = 5;
    private const double AmbiguityMargin = 3;
    private const double MinimumHeadingCosine = 0.8660254; // 30 degrees in either geometry direction
    private const double EndpointAllowance = 5;
    private const double MaxEndpointFraction = 0.15;
    private const int MaxIncidentVertices = 256;
    private const int MaxSectionVertices = 10_000;

    public static NwbRoadMatch? Match(NwbCoordinate[][] paths, IReadOnlyList<NwbRoadSection> sections)
    {
        if (paths is not [var line] || line.Length is < 2 or > MaxIncidentVertices || !line.All(IsCoordinate)
            || sections.Count == 0 || sections.Sum(section => section.Paths.Sum(path => path.Length)) > MaxSectionVertices)
            return null;

        var origin = line[0];
        var metersPerLongitude = 111_320 * Math.Cos(origin.Latitude * Math.PI / 180);
        Point Project(NwbCoordinate point) => new((point.Longitude - origin.Longitude) * metersPerLongitude,
            (point.Latitude - origin.Latitude) * 110_574);

        var incident = Edges(line.Select(Project)).ToArray();
        var length = incident.Sum(edge => edge.Length);
        if (length is < MinLength or > MaxLength) return null;

        var roads = new List<Road>(sections.Count);
        foreach (var section in sections)
        {
            if (section.Paths.Length == 0 || section.Paths.Any(path => path.Length < 2 || !path.All(IsCoordinate)))
                return null;
            var pathsInMeters = section.Paths.Select(path => path.Select(Project).ToArray()).ToArray();
            var edges = pathsInMeters.SelectMany(Edges).ToArray();
            if (edges.Length == 0) return null;
            var key = new RoadKey(Key(section.StreetName), Key(section.RoadNumber), Key(section.Carriageway),
                Key(section.ParallelPosition));
            roads.Add(new Road(section, key, edges, pathsInMeters[0][0], pathsInMeters[^1][^1]));
        }

        var steps = (int)Math.Ceiling(length / SampleSpacing);
        var hits = new Hit[steps + 1];
        var allSections = new HashSet<long>();
        var edgeIndex = 0;
        var edgeOffset = 0.0;
        for (var sample = 0; sample <= steps; sample++)
        {
            var offset = length * sample / steps;
            while (edgeIndex < incident.Length - 1 && offset > edgeOffset + incident[edgeIndex].Length)
                edgeOffset += incident[edgeIndex++].Length;
            var edge = incident[edgeIndex];
            var point = edge.Start + edge.Heading * (offset - edgeOffset);
            if (MatchSample(point, edge.Heading, roads, allSections) is not { } hit) return null;
            if (sample > 0 && hits[sample - 1].Road.Section.Id != hit.Road.Section.Id
                && !SharesNearbyJunction(hits[sample - 1].Road, hit.Road, point, SampleSpacing + MaxGap))
                return null;
            hits[sample] = hit;
        }

        var main = hits[steps / 2].Road;
        var label = main.Key.RoadNumber is null ? main.Section.StreetName : main.Section.RoadNumber;
        if (string.IsNullOrWhiteSpace(label) || label.Length > 80 || label.Any(char.IsControl)
            || main.Key.Carriageway is not ("RB" or "HR") || hits.Average(hit => hit.Gap) > MaxMeanGap)
            return null;

        var first = Array.FindIndex(hits, hit => hit.Road.Key == main.Key);
        var last = Array.FindLastIndex(hits, hit => hit.Road.Key == main.Key);
        if (hits[first..(last + 1)].Any(hit => hit.Road.Key != main.Key)) return null;

        // A short municipal closure may start or end just beyond the street's junction.
        // Bound that sliver by the first sample on the named road and require an actual junction.
        var startAllowance = first == 0 ? 0 : length * first / steps;
        var endAllowance = last == steps ? 0 : length * (steps - last) / steps;
        if (startAllowance > EndpointAllowance || endAllowance > EndpointAllowance
            || startAllowance + endAllowance > length * MaxEndpointFraction
            || !ValidStreetEnds(hits, first, last, main))
            return null;

        return new NwbRoadMatch(label.Trim(), allSections.ToArray());
    }

    private static Hit? MatchSample(Point point, Point heading, List<Road> roads, HashSet<long> matchedSections)
    {
        var nearby = new List<Hit>();
        foreach (var road in roads)
        {
            var best = double.PositiveInfinity;
            foreach (var edge in road.Edges)
            {
                // GML orders the coordinates of the line without declaring the direction of traffic.
                if (Math.Abs(edge.Heading.Dot(heading)) < MinimumHeadingCosine) continue;
                var delta = point - edge.Start;
                var along = Math.Clamp(delta.Dot(edge.Heading), 0, edge.Length);
                best = Math.Min(best, (delta - edge.Heading * along).SquaredLength);
            }
            if (best <= (MaxGap + AmbiguityMargin) * (MaxGap + AmbiguityMargin))
                nearby.Add(new Hit(road, Math.Sqrt(best)));
        }

        if (nearby.Count == 0) return null;
        var closest = nearby.MinBy(hit => hit.Gap);
        if (closest.Gap > MaxGap || closest.Road.Section.Paths.Length != 1) return null;
        matchedSections.Add(closest.Road.Section.Id);
        foreach (var candidate in nearby)
        {
            if (candidate.Road.Section.Id == closest.Road.Section.Id || candidate.Gap > closest.Gap + AmbiguityMargin)
                continue;
            if (candidate.Road.Key != closest.Road.Key
                || !SharesNearbyJunction(closest.Road, candidate.Road, point, AmbiguityMargin + 1))
                return null;
            // Preserve both section IDs at a shared junction so chainage cannot be estimated from a single section.
            matchedSections.Add(candidate.Road.Section.Id);
        }
        return closest;
    }

    private static bool ValidStreetEnds(Hit[] hits, int first, int last, Road main)
    {
        if (first == 0 && last == hits.Length - 1) return true;
        if (main.Key.RoadNumber is not null || main.Key.Carriageway != "RB") return false;
        return hits[..first].Concat(hits[(last + 1)..]).All(hit =>
            hit.Road.Key.RoadNumber is null && hit.Road.Key.Carriageway == "RB"
            && hit.Road.Key.StreetName is not null);
    }

    private static bool SharesNearbyJunction(Road first, Road second, Point point, double radius)
    {
        return SameJunction(first.Section.StartJunction, first.Start, second.Section.StartJunction, second.Start)
            || SameJunction(first.Section.StartJunction, first.Start, second.Section.EndJunction, second.End)
            || SameJunction(first.Section.EndJunction, first.End, second.Section.StartJunction, second.Start)
            || SameJunction(first.Section.EndJunction, first.End, second.Section.EndJunction, second.End);

        bool SameJunction(long? firstId, Point firstPoint, long? secondId, Point secondPoint) =>
            firstId is > 0 && firstId == secondId
            && (point - firstPoint).SquaredLength <= radius * radius
            && (point - secondPoint).SquaredLength <= radius * radius;
    }

    private static bool IsCoordinate(NwbCoordinate point) =>
        point.Latitude is >= 50 and <= 54 && point.Longitude is >= 2 and <= 8;

    private static string? Key(string? value) => value?.Trim().ToUpperInvariant() is { Length: > 0 } key and not "#"
        ? key : null;

    private static IEnumerable<Edge> Edges(IEnumerable<Point> points)
    {
        using var cursor = points.GetEnumerator();
        if (!cursor.MoveNext()) yield break;
        var start = cursor.Current;
        while (cursor.MoveNext())
        {
            var end = cursor.Current;
            var delta = end - start;
            var length = Math.Sqrt(delta.SquaredLength);
            if (length > 0) yield return new Edge(start, delta * (1 / length), length);
            start = end;
        }
    }

    private readonly record struct Point(double X, double Y)
    {
        public double SquaredLength => Dot(this);
        public double Dot(Point other) => X * other.X + Y * other.Y;
        public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);
        public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
        public static Point operator *(Point a, double scale) => new(a.X * scale, a.Y * scale);
    }

    private readonly record struct Edge(Point Start, Point Heading, double Length);
    private readonly record struct RoadKey(string? StreetName, string? RoadNumber, string? Carriageway, string? ParallelPosition);
    private sealed record Road(NwbRoadSection Section, RoadKey Key, Edge[] Edges, Point Start, Point End);
    private readonly record struct Hit(Road Road, double Gap);
}
