namespace SEdit.Core;

public static class ShapeAreaPicker
{
    private sealed record Segment(string Start, string End, string LinkId);
    private sealed record HalfEdge(int SegmentIndex, string From, string To, string LinkId);
    public sealed record ClosedBoundary(IReadOnlyList<Point> Points, IReadOnlyList<string> LinkIds, double Area);
    public enum PickStatus { Found, NoClosedArea, PointOutside }
    public sealed record PickResult(PickStatus Status, IReadOnlyList<string> LinkIds);

    public static PickResult PickBoundary(
        IReadOnlyList<(string Id, Link Link)> links,
        IReadOnlyDictionary<string, Point> points,
        double x,
        double y)
    {
        IReadOnlyList<ClosedBoundary> boundaries = FindClosedBoundaries(links, points);
        if (boundaries.Count == 0) return new PickResult(PickStatus.NoClosedArea, Array.Empty<string>());

        ClosedBoundary? selected = boundaries.Where(boundary => Contains(boundary.Points, x, y))
            .OrderBy(boundary => boundary.Area)
            .FirstOrDefault();
        if (selected == null) return new PickResult(PickStatus.PointOutside, Array.Empty<string>());

        var deductions = boundaries
            .Where(candidate => !ReferenceEquals(candidate, selected) && IsStrictlyContained(candidate.Points, selected.Points))
            .ToList();
        var directDeductions = deductions
            .Where(candidate => !deductions.Any(other => !ReferenceEquals(other, candidate) &&
                IsStrictlyContained(candidate.Points, other.Points)));
        string[] selectedIds = directDeductions
            .Prepend(selected!)
            .SelectMany(boundary => boundary.LinkIds)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new PickResult(PickStatus.Found, selectedIds);
    }

    public static IReadOnlyList<ClosedBoundary> FindClosedBoundaries(
        IReadOnlyList<(string Id, Link Link)> links,
        IReadOnlyDictionary<string, Point> points)
    {
        var pointMap = points.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        var segments = new List<Segment>();
        foreach (var (id, link) in links)
        {
            var path = new List<string> { link.Start };
            if (link.PathPoints is { Count: > 0 }) path.AddRange(link.PathPoints.Select(point => point.Name));
            path.Add(link.End);
            for (int i = 0; i < path.Count - 1; i++)
                if (!string.Equals(path[i], path[i + 1], StringComparison.OrdinalIgnoreCase) &&
                    pointMap.ContainsKey(path[i]) && pointMap.ContainsKey(path[i + 1]))
                    segments.Add(new Segment(path[i], path[i + 1], id));
        }

        var halfEdges = new List<HalfEdge>(segments.Count * 2);
        for (int i = 0; i < segments.Count; i++)
        {
            Segment segment = segments[i];
            halfEdges.Add(new HalfEdge(i, segment.Start, segment.End, segment.LinkId));
            halfEdges.Add(new HalfEdge(i, segment.End, segment.Start, segment.LinkId));
        }

        var outgoing = halfEdges.GroupBy(edge => edge.From).ToDictionary(
            group => group.Key,
            group => group.OrderBy(edge => Math.Atan2(
                pointMap[edge.To].Y - pointMap[edge.From].Y,
                pointMap[edge.To].X - pointMap[edge.From].X)).ToList(),
            StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<HalfEdge>();
        var boundaries = new List<ClosedBoundary>();
        foreach (HalfEdge start in halfEdges)
        {
            if (visited.Contains(start)) continue;
            var face = new List<HalfEdge>();
            HalfEdge current = start;
            bool closed = false;
            for (int step = 0; step <= halfEdges.Count; step++)
            {
                if (!visited.Add(current))
                {
                    closed = current == start;
                    break;
                }
                face.Add(current);
                if (!outgoing.TryGetValue(current.To, out List<HalfEdge>? nextEdges)) break;
                int reverse = nextEdges.FindIndex(edge => edge.SegmentIndex == current.SegmentIndex && edge.To == current.From);
                if (reverse < 0) break;
                current = nextEdges[(reverse - 1 + nextEdges.Count) % nextEdges.Count];
                if (current == start)
                {
                    closed = true;
                    break;
                }
            }
            if (!closed) continue;

            bool removedBridge;
            do
            {
                removedBridge = false;
                for (int i = 0; i < face.Count; i++)
                {
                    int next = (i + 1) % face.Count;
                    HalfEdge first = face[i], second = face[next];
                    if (first.SegmentIndex != second.SegmentIndex || first.From != second.To || first.To != second.From)
                        continue;
                    if (next == 0)
                    {
                        face.RemoveAt(face.Count - 1);
                        face.RemoveAt(0);
                    }
                    else
                    {
                        face.RemoveAt(next);
                        face.RemoveAt(i);
                    }
                    removedBridge = true;
                    break;
                }
            }
            while (removedBridge && face.Count >= 2);

            if (face.Count < 3) continue;
            List<Point> polygon = face.Select(edge => pointMap[edge.From]).ToList();
            double area = Math.Abs(SignedArea(polygon));
            if (area <= 1e-9) continue;
            boundaries.Add(new ClosedBoundary(polygon,
                face.Select(edge => edge.LinkId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), area));
        }
        var uniqueBoundaries = new List<ClosedBoundary>();
        foreach (ClosedBoundary boundary in boundaries)
            if (!uniqueBoundaries.Any(existing => SamePolygon(existing.Points, boundary.Points)))
                uniqueBoundaries.Add(boundary);
        return uniqueBoundaries;
    }

    public static bool HasIntersectingBoundaries(IReadOnlyList<ClosedBoundary> boundaries)
    {
        for (int first = 0; first < boundaries.Count; first++)
            for (int second = first + 1; second < boundaries.Count; second++)
            {
                IReadOnlyList<Point> a = boundaries[first].Points;
                IReadOnlyList<Point> b = boundaries[second].Points;
                if (IsStrictlyContained(a, b) || IsStrictlyContained(b, a)) continue;
                for (int i = 0; i < a.Count; i++)
                    for (int j = 0; j < b.Count; j++)
                        if (SegmentsIntersect(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count]))
                            return true;
            }
        return false;
    }

    private static bool SamePolygon(IReadOnlyList<Point> first, IReadOnlyList<Point> second)
    {
        if (first.Count != second.Count) return false;
        for (int start = 0; start < second.Count; start++)
        {
            if (!SamePosition(first[0], second[start])) continue;
            bool forward = true, reverse = true;
            for (int i = 1; i < first.Count && (forward || reverse); i++)
            {
                forward &= SamePosition(first[i], second[(start + i) % second.Count]);
                reverse &= SamePosition(first[i], second[(start - i + second.Count) % second.Count]);
            }
            if (forward || reverse) return true;
        }
        return false;
    }

    private static bool SamePosition(Point first, Point second) =>
        Math.Abs(first.X - second.X) <= 1e-7 && Math.Abs(first.Y - second.Y) <= 1e-7;

    private static double SignedArea(IReadOnlyList<Point> polygon)
    {
        double area = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            Point a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            area += a.X * b.Y - b.X * a.Y;
        }
        return area / 2;
    }

    private static bool Contains(IReadOnlyList<Point> polygon, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            Point a = polygon[i], b = polygon[j];
            double cross = (x - a.X) * (b.Y - a.Y) - (y - a.Y) * (b.X - a.X);
            double dot = (x - a.X) * (x - b.X) + (y - a.Y) * (y - b.Y);
            if (Math.Abs(cross) <= 1e-7 && dot <= 1e-7) return true;
            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    private static bool IsStrictlyContained(IReadOnlyList<Point> child, IReadOnlyList<Point> parent)
    {
        foreach (Point point in child)
            if (OnBoundary(parent, point) || !Contains(parent, point.X, point.Y)) return false;

        for (int childIndex = 0; childIndex < child.Count; childIndex++)
        {
            Point childStart = child[childIndex], childEnd = child[(childIndex + 1) % child.Count];
            for (int parentIndex = 0; parentIndex < parent.Count; parentIndex++)
                if (SegmentsIntersect(childStart, childEnd, parent[parentIndex], parent[(parentIndex + 1) % parent.Count]))
                    return false;
        }
        return true;
    }

    private static bool OnBoundary(IReadOnlyList<Point> polygon, Point point)
    {
        for (int i = 0; i < polygon.Count; i++)
        {
            Point start = polygon[i], end = polygon[(i + 1) % polygon.Count];
            double cross = (point.X - start.X) * (end.Y - start.Y) - (point.Y - start.Y) * (end.X - start.X);
            double dot = (point.X - start.X) * (point.X - end.X) + (point.Y - start.Y) * (point.Y - end.Y);
            if (Math.Abs(cross) <= 1e-7 && dot <= 1e-7) return true;
        }
        return false;
    }

    private static bool SegmentsIntersect(Point a, Point b, Point c, Point d)
    {
        double abc = Cross(a, b, c), abd = Cross(a, b, d);
        double cda = Cross(c, d, a), cdb = Cross(c, d, b);
        if ((abc > 1e-9 && abd < -1e-9 || abc < -1e-9 && abd > 1e-9) &&
            (cda > 1e-9 && cdb < -1e-9 || cda < -1e-9 && cdb > 1e-9)) return true;
        return Math.Abs(abc) <= 1e-9 && OnSegment(a, b, c) ||
               Math.Abs(abd) <= 1e-9 && OnSegment(a, b, d) ||
               Math.Abs(cda) <= 1e-9 && OnSegment(c, d, a) ||
               Math.Abs(cdb) <= 1e-9 && OnSegment(c, d, b);
    }

    private static double Cross(Point a, Point b, Point c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool OnSegment(Point a, Point b, Point point) =>
        point.X >= Math.Min(a.X, b.X) - 1e-9 && point.X <= Math.Max(a.X, b.X) + 1e-9 &&
        point.Y >= Math.Min(a.Y, b.Y) - 1e-9 && point.Y <= Math.Max(a.Y, b.Y) + 1e-9;
}