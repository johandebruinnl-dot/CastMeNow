internal sealed record NwbHectopoint(long SectionId, DateOnly? SectionStartDate, double OffsetMeters,
    int Hectometer, string Side, string? Letter, NwbCoordinate Coordinate);

internal static class NwbChainage
{
    public static (double FromKm, double ToKm)? Estimate(NwbCoordinate[][] paths, NwbRoadSection section,
        IReadOnlyList<NwbHectopoint> markers)
    {
        if (paths is not [[_, _, ..] incident] || section.Paths is not [[_, _, ..] centerline]
            || section.Carriageway != "HR" || section.BeginDate is not { } date
            || section.StartKilometer is not { } startKm || section.EndKilometer is not { } endKm
            || !double.IsFinite(startKm) || !double.IsFinite(endKm) || startKm is < 0 or > 999.9 || endKm is < 0 or > 999.9
            || section.HectoLetter is not (null or "" or "#"))
            return null;

        var side = section.ParallelPosition switch { "L" => "Li", "R" => "Re", _ => null };
        if (side is null) return null;

        var origin = centerline[0];
        var metersPerLongitude = 111_320 * Math.Cos(origin.Latitude * Math.PI / 180);
        Point ToMeters(NwbCoordinate coordinate) => new((coordinate.Longitude - origin.Longitude) * metersPerLongitude,
            (coordinate.Latitude - origin.Latitude) * 111_132);

        var line = centerline.Select(ToMeters).ToArray();
        var offsets = new double[line.Length];
        for (var index = 1; index < line.Length; index++)
            offsets[index] = offsets[index - 1] + Length(line[index] - line[index - 1]);
        var lineLength = offsets[^1];
        var kilometersPerMeter = (endKm - startKm) / lineLength;
        if (!double.IsFinite(kilometersPerMeter) || Math.Abs(kilometersPerMeter) is < .0008 or > .0012)
            return null;

        var projections = incident.Select(coordinate => Closest(ToMeters(coordinate), line, offsets)).ToArray();
        if (projections.Any(projection => projection.Distance > 5)) return null;
        var travel = projections[^1].Offset - projections[0].Offset;
        if (Math.Abs(travel) < 10) return null;
        for (var index = 1; index < projections.Length; index++)
        {
            if ((projections[index].Offset - projections[index - 1].Offset) * Math.Sign(travel) < -2)
                return null;
        }

        var anchors = markers.Where(marker => marker.SectionId == section.Id).OrderBy(marker => marker.OffsetMeters).ToArray();
        foreach (var anchor in anchors)
        {
            // Hectometer labels and meter offsets belong to this exact version and side of the section.
            if (anchor.SectionStartDate != date || anchor.Side != side || anchor.Letter is not (null or "" or "#")
                || !double.IsFinite(anchor.OffsetMeters) || anchor.OffsetMeters < 0 || anchor.OffsetMeters > lineLength + 4
                || anchor.Hectometer is < 0 or > 9_999)
                return null;

            var projected = Closest(ToMeters(anchor.Coordinate), line, offsets);
            var expectedKm = startKm + anchor.OffsetMeters * kilometersPerMeter;
            if (projected.Distance > 4 || Math.Abs(projected.Offset - anchor.OffsetMeters) > 4
                || Math.Abs(anchor.Hectometer / 10.0 - expectedKm) > .02)
                return null;
        }

        var fromOffset = projections.Min(projection => projection.Offset);
        var toOffset = projections.Max(projection => projection.Offset);
        var lower = Array.FindLastIndex(anchors, anchor => anchor.OffsetMeters <= fromOffset);
        var upper = Array.FindIndex(anchors, anchor => anchor.OffsetMeters >= toOffset);
        if (lower < 0 || upper <= lower) return null;

        // Each interval used by the estimate must have consecutive marker values and plausible spacing.
        for (var index = lower; index < upper; index++)
        {
            var first = anchors[index];
            var second = anchors[index + 1];
            if (second.Hectometer - first.Hectometer != Math.Sign(kilometersPerMeter)
                || second.OffsetMeters - first.OffsetMeters is < 80 or > 120)
                return null;
        }

        var firstHm = Interpolate(anchors[lower], anchors[lower + 1], fromOffset);
        var lastHm = Interpolate(anchors[upper - 1], anchors[upper], toOffset);
        return (Math.Floor(Math.Min(firstHm, lastHm)) / 10, Math.Ceiling(Math.Max(firstHm, lastHm)) / 10);
    }

    private static double Interpolate(NwbHectopoint first, NwbHectopoint second, double offset)
    {
        var fraction = (offset - first.OffsetMeters) / (second.OffsetMeters - first.OffsetMeters);
        return first.Hectometer + fraction * (second.Hectometer - first.Hectometer);
    }

    private static (double Distance, double Offset) Closest(Point point, Point[] line, double[] offsets)
    {
        var nearestSquared = double.PositiveInfinity;
        var offset = 0.0;
        for (var index = 1; index < line.Length; index++)
        {
            var segment = line[index] - line[index - 1];
            var lengthSquared = Dot(segment, segment);
            if (lengthSquared <= 0) continue;
            var relative = point - line[index - 1];
            var fraction = Math.Clamp(Dot(relative, segment) / lengthSquared, 0, 1);
            var error = relative - new Point(segment.X * fraction, segment.Y * fraction);
            var errorSquared = Dot(error, error);
            if (errorSquared >= nearestSquared || !double.IsFinite(errorSquared)) continue;
            nearestSquared = errorSquared;
            offset = offsets[index - 1] + Math.Sqrt(lengthSquared) * fraction;
        }
        return (Math.Sqrt(nearestSquared), offset);
    }

    private static double Dot(Point left, Point right) => left.X * right.X + left.Y * right.Y;
    private static double Length(Point point) => Math.Sqrt(Dot(point, point));

    private readonly record struct Point(double X, double Y)
    {
        public static Point operator -(Point left, Point right) => new(left.X - right.X, left.Y - right.Y);
    }
}
