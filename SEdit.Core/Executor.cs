namespace SEdit.Core;

public sealed record Target(double? Offset = null, double? Elevation = null,
    IReadOnlyList<SurfaceVertex>? SurfaceVertices = null, double? SurfaceElevation = null);
public sealed record BaselineValues(double Station = 0, double Elevation = 0, double RegionStart = 0,
    double RegionEnd = 0, double Grade = 0, int TurnDirection = 0)
{
    public double Get(string property) => property switch
    {
        "Station" => Station,
        "Elevation" => Elevation,
        "RegionStart" => RegionStart,
        "RegionEnd" => RegionEnd,
        "Grade" => Grade,
        "TurnDirection" => TurnDirection,
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "unknown baseline property")
    };
}

public sealed record SuperelevationValues(
    bool HasLeftLI = false, bool HasLeftLO = false, bool HasLeftSI = false, bool HasLeftSO = false,
    bool HasRightLI = false, bool HasRightLO = false, bool HasRightSI = false, bool HasRightSO = false,
    double LeftLI = 0, double LeftLO = 0, double LeftSI = 0, double LeftSO = 0,
    double RightLI = 0, double RightLO = 0, double RightSI = 0, double RightSO = 0)
{
    public bool IsDefined(string property) => property switch
    {
        "HasLeftLI" => HasLeftLI,
        "HasLeftLO" => HasLeftLO,
        "HasLeftSI" => HasLeftSI,
        "HasLeftSO" => HasLeftSO,
        "HasRightLI" => HasRightLI,
        "HasRightLO" => HasRightLO,
        "HasRightSI" => HasRightSI,
        "HasRightSO" => HasRightSO,
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "unknown superelevation defined-state property")
    };

    public double GetSlope(string property) => property switch
    {
        "LeftLI" => LeftLI,
        "LeftLO" => LeftLO,
        "LeftSI" => LeftSI,
        "LeftSO" => LeftSO,
        "RightLI" => RightLI,
        "RightLO" => RightLO,
        "RightSI" => RightSI,
        "RightSO" => RightSO,
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "unknown superelevation slope property")
    };
}

public sealed record CantValues(int PivotType = 0, double LeftRailDeltaElevation = 0,
    double RightRailDeltaElevation = 0, double TrackWidth = 0, bool IsDefined = false)
{
    public double GetNumber(string property) => property switch
    {
        "PivotType" => PivotType,
        "LeftRailDeltaElevation" => LeftRailDeltaElevation,
        "RightRailDeltaElevation" => RightRailDeltaElevation,
        "TrackWidth" => TrackWidth,
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "unknown Cant numeric property")
    };
}

public sealed record Point(string Name, double X, double Y, string? Code)
{
    public bool IsOffsetTargeted { get; init; }
    public bool IsValid { get; init; } = true;
    public string? Error { get; init; }
    public string? MarkName { get; init; }
}
public sealed record Link(string Start, string End, string Code)
{
    public List<Point>? PathPoints { get; init; }
    public bool IsCurve { get; init; }
}

/// <summary>Variables as they were when a node started (for the debugger).</summary>
public sealed record TraceStep(string NodeId, IReadOnlyDictionary<string, double> Variables);
public sealed record ExecutionIssue(string NodeId, string Message);

public sealed record Shape(string Name, List<Link> Links, string Code)
{
    public List<Shape> InternalShapes { get; init; } = new();

    public bool CompareWith(Shape peer) =>
        Links.Count == peer.Links.Count &&
        Links.All(link => peer.Links.Contains(link)) &&
        peer.Links.All(link => Links.Contains(link));

    public bool ContainAllLinks(Shape shape) => Links.All(shape.Links.Contains);
}

public sealed record Result(List<Point> Points, List<Link> Links, List<TraceStep> Trace)
{
    public List<Point> AuxiliaryPoints { get; init; } = new();
    /// <summary>Hidden profile vertices used as endpoints of segmented auxiliary links.</summary>
    public List<Point> AuxiliaryLinkPoints { get; init; } = new();
    public List<Link> AuxiliaryLinks { get; init; } = new();
    public List<Shape> Shapes { get; init; } = new();
    public List<string> LinkIds { get; } = new();
    public Dictionary<string, List<string>> LoopOutputLinkIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> OffsetOutputLinkIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Generated IDs parallel to <see cref="AuxiliaryLinks"/>.</summary>
    public List<string> AuxiliaryLinkIds { get; } = new();
    public List<ExecutionIssue> ExecutionIssues { get; } = new();

    /// <summary>Values of the Out parameters (all of them, at their defaults until an Output node sets them).</summary>
    public Dictionary<string, double> Outputs { get; init; } = new();
}

public sealed class GraphException(string nodeId, string message, Exception? inner = null)
    : Exception($"Node '{nodeId}': {message}", inner)
{
    public string NodeId { get; } = nodeId;
    public Result? PartialResult { get; private set; }

    internal void AttachPartialResult(Result result) => PartialResult = result;
}

public sealed class Executor
{
    private const int MaxSteps = 10_000;
    private const int MaxDepth = 32;

    private readonly Graph _graph;
    private readonly IReadOnlyDictionary<string, Target> _targets;
    private readonly IReadOnlyList<GraphEditor.AuxiliaryLinkOutput> _auxiliaryLinkOutputs;
    private readonly BaselineValues _baseline;
    private readonly SuperelevationValues _superelevation;
    private readonly CantValues _cant;
    private readonly bool _isLayoutMode;
    private readonly Dictionary<string, Func<Lookup, double>> _compiled = new();
    private readonly Dictionary<string, double> _constants = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Link> _linksById = new();
    private readonly Dictionary<string, List<Link>> _auxiliaryLinkSegmentsByProducerId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Link>> _auxiliaryLinkSegmentsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Link> _auxiliaryLinkCompositeByProducerId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Link>> _auxiliaryCurveSegments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Point> _loopLastPoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Point> _intersectionHelperPoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _auxiliaryLinkIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _invalidLinkIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeDataOutputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Result _result = new(new(), new(), new());
    private int _steps;

    private sealed class Scope(Dictionary<string, Node> nodes, Point origin,
        Dictionary<string, double>? variables = null, Dictionary<string, double>? valueOutputs = null,
        Dictionary<string, Point>? points = null, HashSet<string>? slopeParameters = null)
    {
        public Dictionary<string, Node> Nodes { get; } = nodes;
        public Point Origin { get; } = origin;
        public Dictionary<string, double> Variables { get; } = variables ?? new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, double> ValueOutputs { get; } = valueOutputs ?? new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Point> Points { get; } = points ?? new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> SlopeParameters { get; } = slopeParameters ?? new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly record struct DataOutput(DataType Type, double Number = 0, bool Boolean = false, string? Text = null,
        Point? Point = null, Link? Link = null);

    private Executor(Graph graph, IReadOnlyDictionary<string, Target> targets, bool isLayoutMode, BaselineValues baseline,
        SuperelevationValues superelevation, CantValues cant)
    {
        _graph = graph;
        _targets = targets;
        _auxiliaryLinkOutputs = GraphEditor.AuxiliaryLinkOutputs(graph);
        _baseline = baseline;
        _superelevation = superelevation;
        _cant = cant;
        _isLayoutMode = isLayoutMode;
        foreach (var choice in graph.Parameters.SelectMany(p => p.Choices ?? new()))
            _constants.TryAdd(choice.Name, choice.Value);
        foreach (var p in graph.Parameters.Where(p => p.Type == ParamType.String))
            _strings[p.Name] = p.Text ?? "";
    }

    public static Result Run(Graph graph,
        IReadOnlyDictionary<string, double>? values = null,
        IReadOnlyDictionary<string, Target>? targets = null,
        bool isLayoutMode = false,
        BaselineValues? baseline = null,
        SuperelevationValues? superelevation = null,
        CantValues? cant = null)
    {
        graph = GraphEditor.EnsureGeneratedPointIds(graph);
        var executor = new Executor(graph, targets ?? new Dictionary<string, Target>(), isLayoutMode,
            baseline ?? new BaselineValues(), superelevation ?? new SuperelevationValues(), cant ?? new CantValues());
        var slopeParameters = graph.Parameters.Where(parameter => parameter.Type == ParamType.Slope)
            .Select(parameter => parameter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scope = new Scope(Index(graph.Nodes), new Point("", 0, 0, null), slopeParameters: slopeParameters);
        foreach (var p in graph.Parameters.Where(p => p.Type != ParamType.String))
        {
            double value = p.Direction == ParamDirection.In && values != null && values.TryGetValue(p.Name, out double v) ? v : p.Default;
            scope.Variables[p.Name] = value;
            if (p.Direction == ParamDirection.Out) executor._result.Outputs[p.Name] = value;
        }
        try
        {
            executor.Chain(graph.Entry, scope, 0);
        }
        catch (GraphException ex)
        {
            ex.AttachPartialResult(executor._result);
            throw;
        }
        return executor._result;
    }

    private static Dictionary<string, Node> Index(List<Node> nodes)
    {
        var map = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
            if (!map.TryAdd(node.Id, node)) throw new GraphException(node.Id, "duplicate id");
        return map;
    }

    private void Chain(string? id, Scope scope, int depth)
    {
        while (!string.IsNullOrEmpty(id))
        {
            if (!scope.Nodes.TryGetValue(id, out var node)) throw new GraphException(id, "node not found");
            if (++_steps > MaxSteps) throw new GraphException(id, "step limit reached (cycle?)");
            if (depth > MaxDepth) throw new GraphException(id, "too deep (recursion?)");

            _result.Trace.Add(new TraceStep(id, new Dictionary<string, double>(scope.Variables)));
            try
            {
                Execute(node, scope, depth);
            }
            catch (Exception ex) when (ex is not GraphException)
            {
                throw new GraphException(id, ex.Message, ex);
            }
            id = node.Next;
        }
    }

    private void Execute(Node node, Scope scope, int depth)
    {
        switch (node)
        {
            case AuxiliaryMarkPointNode markPoint:
                AddMarkPoint(markPoint, scope);
                break;

            case AuxiliaryIntersectionNode intersection:
                AddIntersection(intersection, scope);
                break;

            case IntersectionPointNode intersection:
                AddIntersectionPoint(intersection, scope);
                break;

            case AuxiliaryPointNode p:
                AddPoint(p, scope, isAuxiliary: true);
                break;

            case PointNode p:
                AddPoint(p, scope, isAuxiliary: false);
                break;

            case AuxiliaryCurveNode curve:
                AddCurve(curve, scope);
                break;

            case CurveNode curve:
                AddCurve(curve, scope);
                break;

            case DaylightRoundingNode daylightRounding:
                try { AddDaylightRounding(daylightRounding, scope); }
                catch (GraphException ex)
                {
                    AddInvalidSurfaceLinkEndpoints(daylightRounding.StartPointName, daylightRounding.EndPointName, scope,
                        isAuxiliary: false, nodeId: daylightRounding.Id, error: ex.Message, code: daylightRounding.Code);
                    _invalidLinkIds.Add(daylightRounding.LinkId ?? daylightRounding.Id);
                    _result.ExecutionIssues.Add(new ExecutionIssue(daylightRounding.Id, ex.Message));
                }
                break;

            case FilletArcNode fillet:
                try { AddFilletArc(fillet, scope); }
                catch (GraphException ex)
                {
                    AddInvalidSurfaceLinkEndpoints(fillet.StartPointName, fillet.EndPointName, scope,
                        isAuxiliary: false, nodeId: fillet.Id, error: ex.Message, code: fillet.Code);
                    _invalidLinkIds.Add(fillet.LinkId ?? fillet.Id);
                    _result.ExecutionIssues.Add(new ExecutionIssue(fillet.Id, ex.Message));
                }
                break;

            case OffsetGeometryNode offsetGeometry:
                try { AddOffsetGeometry(offsetGeometry, scope); }
                catch (GraphException ex)
                {
                    AddInvalidSurfaceLinkEndpoints(offsetGeometry.StartPointName, offsetGeometry.EndPointName, scope,
                        isAuxiliary: false, nodeId: offsetGeometry.Id, error: ex.Message, code: offsetGeometry.OffsetCodes);
                    _invalidLinkIds.Add(offsetGeometry.LinkId ?? offsetGeometry.Id);
                    _result.ExecutionIssues.Add(new ExecutionIssue(offsetGeometry.Id, ex.Message));
                }
                break;

            case LoopGeometryNode loopGeometry:
                try { AddLoopGeometry(loopGeometry, scope); }
                catch (GraphException ex)
                {
                    AddInvalidSurfaceLinkEndpoints(loopGeometry.StartPointName, loopGeometry.EndPointName, scope,
                        isAuxiliary: false, nodeId: loopGeometry.Id, error: ex.Message, code: loopGeometry.Code);
                    _invalidLinkIds.Add(loopGeometry.LinkId ?? loopGeometry.Id);
                    _result.ExecutionIssues.Add(new ExecutionIssue(loopGeometry.Id, ex.Message));
                }
                break;

            case AuxiliarySurfaceLinkNode surfaceLink:
                try { AddSurfaceLink(surfaceLink, scope); }
                catch (GraphException ex)
                {
                    AddInvalidSurfaceLinkEndpoints(surfaceLink.StartPointName, surfaceLink.EndPointName, scope,
                        isAuxiliary: true, nodeId: surfaceLink.Id, error: ex.Message);
                    _invalidLinkIds.Add(surfaceLink.Id);
                    _result.ExecutionIssues.Add(new ExecutionIssue(surfaceLink.Id, ex.Message));
                }
                break;

            case SurfaceLinkNode surfaceLink:
                try { AddSurfaceLink(surfaceLink, scope); }
                catch (GraphException ex)
                {
                    AddInvalidSurfaceLinkEndpoints(surfaceLink.StartPointName, surfaceLink.EndPointName, scope,
                        isAuxiliary: false, nodeId: surfaceLink.Id, error: ex.Message,
                        code: surfaceLink.Code);
                    _invalidLinkIds.Add(surfaceLink.LinkId ?? surfaceLink.Id);
                    _result.ExecutionIssues.Add(new ExecutionIssue(surfaceLink.Id, ex.Message));
                }
                break;

            case AuxiliaryLinkNode l:
                AddLinkNode(l, scope, isAuxiliary: true);
                break;

            case LinkNode l:
                AddLinkNode(l, scope, isAuxiliary: false);
                break;

            case SetNode s:
                double setValue = Eval(s.Value, scope);
                scope.Variables[s.Variable] = setValue;
                scope.ValueOutputs[s.Id] = setValue;
                break;

            case BranchNode b:
                Chain(EvalBranchCondition(b, scope) ? b.Then : b.Else, scope, depth + 1);
                break;

            case LayoutModeNode layoutMode:
                Chain(_isLayoutMode ? layoutMode.Layout : layoutMode.Normal, scope, depth + 1);
                break;

            case LoopNode loop:
                double count = Eval(loop.Count, scope);
                if (!(count >= 0 && count <= MaxSteps)) throw new GraphException(loop.Id, $"bad loop count {count}");
                for (int i = 0; i < (int)count; i++)
                {
                    scope.Variables[loop.Index] = i;
                    Chain(loop.Body, scope, depth + 1);
                }
                break;

            case CallNode call:
                Call(call, scope, depth);
                break;

            case ShapeNode shape:
                AddShape(shape, scope);
                break;

            case OutputNode output:
                var parameter = _graph.Parameters.FirstOrDefault(p => p.Name == output.Parameter && p.Direction == ParamDirection.Out)
                    ?? throw new KeyNotFoundException($"'{output.Parameter}' is not an Out parameter");
                double value = Eval(output.Value, scope);
                scope.Variables[parameter.Name] = value;
                _result.Outputs[parameter.Name] = value;
                break;
            case PropertyNode:
            case MathNode:
            case LogicNode:
            case BaselineNode:
            case SENode:
            case CantNode:
                break;
        }
    }

    private void AddFilletArc(FilletArcNode node, Scope scope)
    {
        string firstId = LinkReference(node, "FirstLink", node.FirstLink, scope)
            ?? throw new GraphException(node.Id, "First Link is required");
        string secondId = LinkReference(node, "SecondLink", node.SecondLink, scope)
            ?? throw new GraphException(node.Id, "Second Link is required");
        if (_invalidLinkIds.Contains(firstId) || _invalidLinkIds.Contains(secondId))
            throw new GraphException(node.Id, "a selected link is invalid");
        List<Link> firstSegments = GetLinkSegments(firstId, node.Id).ToList();
        List<Link> secondSegments = GetLinkSegments(secondId, node.Id).ToList();
        Link? firstSegment = null, secondSegment = null;
        string? cornerName = null;
        foreach (Link a in firstSegments)
        foreach (Link b in secondSegments)
        {
            string? shared = new[] { a.Start, a.End }.FirstOrDefault(name =>
                string.Equals(name, b.Start, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, b.End, StringComparison.OrdinalIgnoreCase));
            if (shared == null) continue;
            firstSegment = a;
            secondSegment = b;
            cornerName = shared;
            break;
        }
        if (firstSegment == null || secondSegment == null || cornerName == null)
            throw new GraphException(node.Id, "First Link and Second Link must share an endpoint");

        Point corner = LookupPoint(cornerName);
        Point firstOther = LookupPoint(string.Equals(firstSegment.Start, cornerName, StringComparison.OrdinalIgnoreCase)
            ? firstSegment.End : firstSegment.Start);
        Point secondOther = LookupPoint(string.Equals(secondSegment.Start, cornerName, StringComparison.OrdinalIgnoreCase)
            ? secondSegment.End : secondSegment.Start);
        double firstLength = Hypotenuse(firstOther.X - corner.X, firstOther.Y - corner.Y);
        double secondLength = Hypotenuse(secondOther.X - corner.X, secondOther.Y - corner.Y);
        if (firstLength <= 1e-10 || secondLength <= 1e-10)
            throw new GraphException(node.Id, "selected links are degenerate at their shared point");
        double ux = (firstOther.X - corner.X) / firstLength;
        double uy = (firstOther.Y - corner.Y) / firstLength;
        double vx = (secondOther.X - corner.X) / secondLength;
        double vy = (secondOther.Y - corner.Y) / secondLength;
        double angle = Math.Acos(Math.Clamp(ux * vx + uy * vy, -1, 1));
        if (angle <= 1e-6 || Math.PI - angle <= 1e-6)
            throw new GraphException(node.Id, "selected links do not form a fillet angle");
        double parameter = Eval(node.RoundParameter, scope);
        if (!double.IsFinite(parameter) || parameter <= 0)
            throw new GraphException(node.Id, "Round Parameter must be a positive finite number");
        double tessellationValue = Eval(node.Tessellation, scope);
        if (!double.IsFinite(tessellationValue) || tessellationValue is < 2 or > 100 || tessellationValue != Math.Truncate(tessellationValue))
            throw new GraphException(node.Id, "Tessellation must be an integer between 2 and 100");
        double sweep = Math.PI - angle;
        double radius = node.RoundBy == "By Radius" ? parameter : parameter / sweep;
        double tangent = radius * Math.Tan(sweep / 2);
        if (tangent > firstLength + 1e-9 || tangent > secondLength + 1e-9)
            throw new GraphException(node.Id, "rounding parameter does not fit both links");

        double startX = corner.X + ux * tangent, startY = corner.Y + uy * tangent;
        double endX = corner.X + vx * tangent, endY = corner.Y + vy * tangent;
        double bx = ux + vx, by = uy + vy, bisectorLength = Hypotenuse(bx, by);
        if (bisectorLength <= 1e-10) throw new GraphException(node.Id, "selected links do not form a fillet angle");
        double centerDistance = radius / Math.Sin(angle / 2);
        var center = new Point("fillet-center", corner.X + bx / bisectorLength * centerDistance,
            corner.Y + by / bisectorLength * centerDistance, null);
        Point start = AddGeneratedPoint(node.StartPointName, startX, startY,
            node.StartPointCode == null ? null : Text(node.StartPointCode), scope);
        Point end = AddGeneratedPoint(node.EndPointName, endX, endY,
            node.EndPointCode == null ? null : Text(node.EndPointCode), scope);
        int tessellation = (int)tessellationValue;
        var path = new List<Point>();
        for (int i = 1; i < tessellation; i++)
        {
            (double x, double y) = PointOnArc(start, end, center, (double)i / tessellation);
            path.Add(new Point($"{node.Id}_fillet_{i}", x, y, null));
        }
        AddLink(node.LinkId ?? node.Id, new Link(start.Name, end.Name, Text(node.Code))
        {
            PathPoints = path,
            IsCurve = true
        }, node.Id);
    }

    private void AddOffsetGeometry(OffsetGeometryNode node, Scope scope)
    {
        List<string> linkIds = SelectedLinkIds(node, node.Links, scope);
        List<Point> source = ReadLinkPolyline(linkIds, node.Id, rejectCurves: true);
        if (source.Count < 2) throw new GraphException(node.Id, "selected links do not form a usable polyline");
        double distance = Eval(node.OffsetDistance, scope);
        if (!double.IsFinite(distance)) throw new GraphException(node.Id, "Offset Distance must be finite");

        bool closed = string.Equals(source[0].Name, source[^1].Name, StringComparison.OrdinalIgnoreCase);
        int vertexCount = closed ? source.Count - 1 : source.Count;
        if (vertexCount < 2) throw new GraphException(node.Id, "selected links do not form a usable polyline");
        double offsetDistance = distance;
        if (closed)
        {
            double signedArea = 0;
            for (int i = 0; i < vertexCount; i++)
            {
                Point current = source[i], next = source[(i + 1) % vertexCount];
                signedArea += current.X * next.Y - next.X * current.Y;
            }
            if (signedArea > 0) offsetDistance = -distance;
        }
        else if (_result.LinkIds.Count == _result.Links.Count)
        {
            var boundaryPoints = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
            foreach (Point point in _result.Points) boundaryPoints.TryAdd(point.Name, point);
            foreach (Link link in _result.Links)
                if (link.PathPoints is { Count: > 0 })
                    foreach (Point pathPoint in link.PathPoints)
                        boundaryPoints.TryAdd(pathPoint.Name, pathPoint);

            var existingLinks = _result.Links.Zip(_result.LinkIds, (link, id) => (Id: id, Link: link)).ToList();
            var enclosingBoundary = ShapeAreaPicker.FindClosedBoundaries(existingLinks, boundaryPoints)
                .Where(boundary => linkIds.All(id => boundary.LinkIds.Contains(id, StringComparer.OrdinalIgnoreCase)))
                .OrderBy(boundary => boundary.Area)
                .FirstOrDefault();
            if (enclosingBoundary != null && source.Count >= 2)
            {
                bool? followsBoundary = null;
                for (int i = 0; i < enclosingBoundary.Points.Count; i++)
                {
                    string startName = enclosingBoundary.Points[i].Name;
                    string endName = enclosingBoundary.Points[(i + 1) % enclosingBoundary.Points.Count].Name;
                    if (string.Equals(startName, source[0].Name, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(endName, source[1].Name, StringComparison.OrdinalIgnoreCase))
                    {
                        followsBoundary = true;
                        break;
                    }
                    if (string.Equals(startName, source[1].Name, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(endName, source[0].Name, StringComparison.OrdinalIgnoreCase))
                    {
                        followsBoundary = false;
                        break;
                    }
                }

                if (followsBoundary.HasValue)
                {
                    double signedArea = 0;
                    for (int i = 0; i < enclosingBoundary.Points.Count; i++)
                    {
                        Point current = enclosingBoundary.Points[i];
                        Point next = enclosingBoundary.Points[(i + 1) % enclosingBoundary.Points.Count];
                        signedArea += current.X * next.Y - next.X * current.Y;
                    }
                    if (Math.Abs(signedArea) > 1e-9)
                        offsetDistance = distance * (signedArea > 0 ? -1 : 1) * (followsBoundary.Value ? 1 : -1);
                }
            }
        }
        var offset = new List<(double X, double Y)>(source.Count);
        for (int i = 0; i < vertexCount; i++)
        {
            Point vertex = source[i];
            bool hasPrevious = closed || i > 0;
            bool hasNext = closed || i < vertexCount - 1;
            if (!hasPrevious || !hasNext)
            {
                Point neighbor = hasNext ? source[(i + 1) % vertexCount] : source[(i - 1 + vertexCount) % vertexCount];
                double dx = neighbor.X - vertex.X, dy = neighbor.Y - vertex.Y;
                double length = Hypotenuse(dx, dy);
                if (length <= 1e-10) throw new GraphException(node.Id, "selected links contain a zero-length segment");
                double sign = hasNext ? 1 : -1;
                offset.Add((vertex.X - sign * dy / length * offsetDistance, vertex.Y + sign * dx / length * offsetDistance));
                continue;
            }

            Point previous = source[(i - 1 + vertexCount) % vertexCount];
            Point next = source[(i + 1) % vertexCount];
            double previousDx = vertex.X - previous.X, previousDy = vertex.Y - previous.Y;
            double nextDx = next.X - vertex.X, nextDy = next.Y - vertex.Y;
            double previousLength = Hypotenuse(previousDx, previousDy), nextLength = Hypotenuse(nextDx, nextDy);
            if (previousLength <= 1e-10 || nextLength <= 1e-10)
                throw new GraphException(node.Id, "selected links contain a zero-length segment");
            double p1x = vertex.X - previousDy / previousLength * offsetDistance;
            double p1y = vertex.Y + previousDx / previousLength * offsetDistance;
            double p2x = vertex.X - nextDy / nextLength * offsetDistance;
            double p2y = vertex.Y + nextDx / nextLength * offsetDistance;
            double denominator = Cross(previousDx, previousDy, nextDx, nextDy);
            if (Math.Abs(denominator) <= 1e-12)
            {
                if (previousDx * nextDx + previousDy * nextDy < 0)
                    throw new GraphException(node.Id, "selected polyline reverses direction at an offset vertex");
                offset.Add(((p1x + p2x) / 2, (p1y + p2y) / 2));
                continue;
            }
            double alongPrevious = Cross(p2x - p1x, p2y - p1y, nextDx, nextDy) / denominator;
            offset.Add((p1x + alongPrevious * previousDx, p1y + alongPrevious * previousDy));
        }
        if (closed) offset.Add(offset[0]);

        var outputPoints = new List<Point>(offset.Count);
        for (int i = 0; i < offset.Count; i++)
        {
            if (closed && i == offset.Count - 1)
            {
                outputPoints.Add(outputPoints[0]);
                continue;
            }
            string name = i == 0 ? node.StartPointName : i == offset.Count - 1 ? node.EndPointName : NewGeneratedPointId();
            outputPoints.Add(AddGeneratedPoint(name, offset[i].X, offset[i].Y, null, scope));
        }
        string code = string.Join(",", node.OffsetCodes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        List<string> outputLinkIds = GraphEditor.OffsetOutputLinkIds(_graph, node).ToList();
        var linkRanges = new List<(int Start, int End)>();
        foreach (string inputLinkId in linkIds)
        {
            Link inputLink = FindLink(inputLinkId);
            int start = source.FindIndex(point => string.Equals(point.Name, inputLink.Start, StringComparison.OrdinalIgnoreCase));
            int end = source.FindIndex(point => string.Equals(point.Name, inputLink.End, StringComparison.OrdinalIgnoreCase));
            if (start < 0 || end < 0)
                throw new GraphException(node.Id, $"input link '{inputLinkId}' does not match the selected polyline");
            if (start == end && inputLink.PathPoints is { Count: > 0 })
            {
                start = 0;
                end = source.Count - 1;
            }
            if (start == end)
                throw new GraphException(node.Id, $"input link '{inputLinkId}' has no offset length");
            int rangeStart = Math.Min(start, end), rangeEnd = Math.Max(start, end);
            if (string.Equals(source[0].Name, source[^1].Name, StringComparison.OrdinalIgnoreCase) &&
                (start == 0 && end == source.Count - 2 || end == 0 && start == source.Count - 2))
            {
                rangeStart = source.Count - 2;
                rangeEnd = source.Count - 1;
            }
            linkRanges.Add((rangeStart, rangeEnd));
        }
        linkRanges = linkRanges.OrderBy(range => range.Start).ToList();
        if (linkRanges.Count != outputLinkIds.Count)
            throw new GraphException(node.Id, "each selected link must have one offset output");
        for (int i = 0; i < linkRanges.Count; i++)
        {
            var (start, end) = linkRanges[i];
            AddLink(outputLinkIds[i], new Link(outputPoints[start].Name, outputPoints[end].Name, code)
            {
                PathPoints = outputPoints.Skip(start + 1).Take(end - start - 1).ToList()
            }, i == 0 ? node.Id : null);
        }
        _result.OffsetOutputLinkIds[node.Id] = outputLinkIds;
    }

    private void AddLoopGeometry(LoopGeometryNode node, Scope scope)
    {
        List<string> linkIds = SelectedLinkIds(node, node.Links, scope);
        List<Point> source = ReadLinkPolyline(linkIds, node.Id, rejectCurves: false);
        if (source.Count < 2) throw new GraphException(node.Id, "selected links do not form a usable polyline");
        double repetitionValue = Eval(node.LoopRepetition, scope);
        if (!double.IsFinite(repetitionValue) || repetitionValue is < 1 or > 100 || repetitionValue != Math.Truncate(repetitionValue))
            throw new GraphException(node.Id, "Loop Repetition must be an integer between 1 and 100");
        int repetitions = (int)repetitionValue;
        double dx = source[^1].X - source[0].X, dy = source[^1].Y - source[0].Y;

        Target? target = null;
        if (!_isLayoutMode && !string.IsNullOrWhiteSpace(node.SurfaceTarget))
        {
            if (!_targets.TryGetValue(node.SurfaceTarget, out target))
                throw new GraphException(node.Id, $"surface target '{node.SurfaceTarget}' is not enabled or available");
        }
        var repeated = new List<Point>();
        var iterationRanges = new List<(int Start, int End)>();
        bool reachedTarget = false;
        for (int iteration = 1; iteration <= repetitions && !reachedTarget && Hypotenuse(dx, dy) > 1e-10; iteration++)
        {
            int iterationStartCount = repeated.Count;
            int rangeStart = repeated.Count == 0 ? 0 : repeated.Count - 1;
            foreach (Point sourcePoint in source)
            {
                var translated = new Point("loop-internal", sourcePoint.X + dx * iteration, sourcePoint.Y + dy * iteration, null);
                if (repeated.Count > 0 && target != null)
                {
                    Point prior = repeated[^1];
                    List<SurfaceVertex> profile = SurfaceVertices(target);
                    double minX = Math.Min(prior.X, translated.X);
                    double maxX = Math.Max(prior.X, translated.X);
                    foreach ((Point a, Point b) in SurfaceSegments(target, profile, minX, maxX))
                    {
                        if (!TryIntersect(prior, translated, a, b, false, false, false, false, out _, out _)) continue;
                        if (repeated.Count > iterationStartCount)
                            repeated.RemoveRange(iterationStartCount, repeated.Count - iterationStartCount);
                        reachedTarget = true;
                        break;
                    }
                }
                if (reachedTarget) break;
                if (repeated.Count == 0 || Hypotenuse(repeated[^1].X - translated.X, repeated[^1].Y - translated.Y) > 1e-10)
                    repeated.Add(translated);
            }
            if (!reachedTarget && repeated.Count - 1 > rangeStart)
                iterationRanges.Add((rangeStart, repeated.Count - 1));
        }
        if (repeated.Count < 2)
        {
            _result.LoopOutputLinkIds[node.Id] = [];
            _loopLastPoints[node.Id] = source[^1];
            return;
        }

        var outputPoints = new List<Point>(repeated.Count);
        for (int i = 0; i < repeated.Count; i++)
        {
            string name = i == 0 ? node.StartPointName : i == repeated.Count - 1 ? node.EndPointName : NewGeneratedPointId();
            outputPoints.Add(AddGeneratedPoint(name, repeated[i].X, repeated[i].Y, null, scope));
        }
        string code = string.Join(",", linkIds.Select(id => _linksById.GetValueOrDefault(id)?.Code)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase));
        var outputLinkIds = new List<string>(iterationRanges.Count);
        foreach (var (start, end) in iterationRanges)
        {
            string requestedLinkId = node.LinkId ?? node.Id;
            string linkId = outputLinkIds.Count == 0 && !_result.LinkIds.Contains(requestedLinkId, StringComparer.OrdinalIgnoreCase)
                ? requestedLinkId
                : NewGeneratedLinkId();
            var link = new Link(outputPoints[start].Name, outputPoints[end].Name, code)
            {
                PathPoints = outputPoints.Skip(start + 1).Take(end - start - 1).ToList()
            };
            AddLink(linkId, link, outputLinkIds.Count == 0 ? node.Id : null);
            outputLinkIds.Add(linkId);
        }
        _result.LoopOutputLinkIds[node.Id] = outputLinkIds;
        _loopLastPoints[node.Id] = outputPoints[^1];
    }

    private List<string> SelectedLinkIds(Node node, string values, Scope scope)
    {
        var result = values.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var (input, sourceId, outputPort) in GraphEditor.DataInputEdges(node)
                     .Where(edge => GraphEditor.IsMultiLinkInput(node, edge.Input)))
        {
            if (outputPort == LoopGeometryNode.LinksOutputPin)
            {
                if (!_result.LoopOutputLinkIds.TryGetValue(sourceId, out List<string>? outputLinkIds))
                    throw new GraphException(node.Id, $"'{input}' input '{sourceId}' has no generated links");
                result.AddRange(outputLinkIds);
                continue;
            }
            if (outputPort == OffsetGeometryNode.LinksOutputPin)
            {
                if (!_result.OffsetOutputLinkIds.TryGetValue(sourceId, out List<string>? outputLinkIds))
                    throw new GraphException(node.Id, $"'{input}' input '{sourceId}' has no generated offset links");
                result.AddRange(outputLinkIds);
                continue;
            }
            DataOutput output = EvalDataOutput(sourceId, scope, outputPort);
            if (output.Link != null)
                result.Add(sourceId);
            else
                throw new GraphException(node.Id, $"'{input}' input '{sourceId}' is not a Link");
        }
        result = result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (result.Count == 0) throw new GraphException(node.Id, "at least one link is required");
        if (result.Any(_invalidLinkIds.Contains)) throw new GraphException(node.Id, "a selected link is invalid");
        return result;
    }

    private static IEnumerable<(Point A, Point B)> SurfaceSegments(Target target, IReadOnlyList<SurfaceVertex> profile,
        double minX, double maxX)
    {
        if (profile.Count < 2)
        {
            if (target.SurfaceElevation is not double y) yield break;
            yield return (new Point("surface-start", minX - 1, y, null),
                new Point("surface-end", maxX + 1, y, null));
            yield break;
        }

        double padding = Math.Abs(maxX - minX) <= 1e-12 ? 1 : 0;
        double extendedMinX = minX - padding;
        double extendedMaxX = maxX + padding;
        SurfaceVertex first = profile[0];
        if (extendedMinX < first.X)
        {
            double endX = Math.Min(extendedMaxX, first.X);
            yield return (new Point("surface-start", extendedMinX, SurfaceElevationAt(target, extendedMinX), null),
                new Point("surface-end", endX, SurfaceElevationAt(target, endX), null));
        }

        for (int i = 0; i < profile.Count - 1; i++)
            yield return (new Point("surface-start", profile[i].X, profile[i].Y, null),
                new Point("surface-end", profile[i + 1].X, profile[i + 1].Y, null));

        SurfaceVertex last = profile[^1];
        if (extendedMaxX > last.X)
        {
            double startX = Math.Max(extendedMinX, last.X);
            yield return (new Point("surface-start", startX, SurfaceElevationAt(target, startX), null),
                new Point("surface-end", extendedMaxX, SurfaceElevationAt(target, extendedMaxX), null));
        }
    }

    private List<Point> ReadLinkPolyline(IReadOnlyList<string> linkIds, string nodeId, bool rejectCurves)
    {
        var segments = new List<Link>();
        foreach (string id in linkIds)
        {
            if (_linksById.TryGetValue(id, out Link? composite) && rejectCurves && composite.IsCurve)
                throw new GraphException(nodeId, $"curved link '{id}' cannot be offset");
            segments.AddRange(GetLinkSegments(id, nodeId));
        }
        if (segments.Count == 0) return [];
        var degree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Link segment in segments)
        {
            degree[segment.Start] = degree.GetValueOrDefault(segment.Start) + 1;
            degree[segment.End] = degree.GetValueOrDefault(segment.End) + 1;
        }
        if (degree.Values.Any(value => value > 2)) throw new GraphException(nodeId, "selected links branch and do not form one polyline");
        var pointOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _result.Points.Count; i++)
            pointOrder.TryAdd(_result.Points[i].Name, i);
        int PointOrder(string name) => pointOrder.GetValueOrDefault(name, int.MaxValue);

        string current = degree.Where(pair => pair.Value == 1).Select(pair => pair.Key)
            .OrderBy(PointOrder).ThenBy(name => name, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
            ?? degree.Keys.OrderBy(PointOrder).ThenBy(name => name, StringComparer.OrdinalIgnoreCase).First();
        string first = current;
        var remaining = segments.ToList();
        var points = new List<Point> { LookupPoint(current) };
        while (remaining.Count > 0)
        {
            var candidates = remaining.Select((segment, index) => (
                    Index: index,
                    Next: string.Equals(segment.Start, current, StringComparison.OrdinalIgnoreCase) ? segment.End
                        : string.Equals(segment.End, current, StringComparison.OrdinalIgnoreCase) ? segment.Start
                        : null))
                .Where(candidate => candidate.Next != null)
                .OrderBy(candidate => PointOrder(candidate.Next!))
                .ThenBy(candidate => candidate.Next!, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (candidates.Count == 0) throw new GraphException(nodeId, "selected links are disconnected");
            var next = candidates[0];
            current = next.Next!;
            points.Add(LookupPoint(current));
            remaining.RemoveAt(next.Index);
        }
        if (degree.Values.Count(value => value == 1) is not (0 or 2))
            throw new GraphException(nodeId, "selected links do not form an open or closed polyline");
        if (degree.Values.All(value => value == 2) && !string.Equals(current, first, StringComparison.OrdinalIgnoreCase))
            throw new GraphException(nodeId, "selected links do not form one closed polyline");
        return points;
    }

    private void AddMarkPoint(AuxiliaryMarkPointNode node, Scope scope)
    {
        string? fromName = PointReference(node, "From", node.From, scope);
        Point from = fromName == null ? scope.Origin : Find(fromName, scope);
        if (!from.IsValid)
        {
            string message = $"point '{from.Name}' is invalid";
            AddInvalidPoint(GraphEditor.PointOutputId(node), scope, isAuxiliary: true, error: message, nodeId: node.Id);
            return;
        }
        Point point = AddAuxiliaryPoint(GraphEditor.PointOutputId(node), from.X + Eval(node.DeltaX, scope),
            from.Y + Eval(node.DeltaY, scope), scope, node.MarkName);
        scope.Points[node.Id] = point;
    }

    private void AddSurfaceLink(AuxiliarySurfaceLinkNode node, Scope scope)
        => AddSurfaceLink(node.Id, node.Id, node.SurfaceTarget, node.StartX, node.EndX, node.StartOffsetTarget, node.EndOffsetTarget,
            node.Depth, node.StartPointName, node.EndPointName, null, null, "", node.DepthForLayoutMode, scope, isAuxiliary: true);

    private void AddSurfaceLink(SurfaceLinkNode node, Scope scope)
        => AddSurfaceLink(node.Id, node.LinkId ?? node.Id, node.SurfaceTarget, node.StartX, node.EndX, node.StartOffsetTarget, node.EndOffsetTarget,
            node.Depth, node.StartPointName, node.EndPointName, node.StartPointCode, node.EndPointCode, Text(node.Code),
            node.DepthForLayoutMode, scope, isAuxiliary: false);

    private void AddSurfaceLink(string nodeId, string linkId, string surfaceTargetName, string startXExpression, string endXExpression,
        string? startOffsetTarget, string? endOffsetTarget, string depthExpression, string startName, string endName,
        string? startPointCode, string? endPointCode, string linkCode, string layoutDepthExpression, Scope scope, bool isAuxiliary)
    {
        double startX = SurfaceLinkX(startOffsetTarget, startXExpression, nodeId, scope);
        double endX = SurfaceLinkX(endOffsetTarget, endXExpression, nodeId, scope);
        double depth = Eval(_isLayoutMode ? layoutDepthExpression : depthExpression, scope);
        Target? surface = _isLayoutMode ? null : SurfaceTargetForLink(surfaceTargetName, nodeId);
        double startY = surface == null ? depth : SurfaceElevationAt(surface, startX) - depth;
        double endY = surface == null ? depth : SurfaceElevationAt(surface, endX) - depth;
        if (string.IsNullOrWhiteSpace(startName) || string.IsNullOrWhiteSpace(endName))
            throw new GraphException(nodeId, "start and end point names are required");
        if (string.Equals(startName, endName, StringComparison.OrdinalIgnoreCase))
            throw new GraphException(nodeId, "start and end point names must be different");
        if (string.Equals(startName, "Origin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(endName, "Origin", StringComparison.OrdinalIgnoreCase))
            throw new GraphException(nodeId, "point name 'Origin' is reserved");
        Point start = isAuxiliary
            ? AddAuxiliaryPoint(startName, startX, startY, scope)
            : AddGeneratedPoint(startName, startX, startY, startPointCode == null ? null : Text(startPointCode), scope,
                isOffsetTargeted: startOffsetTarget != null);
        Point end = isAuxiliary
            ? AddAuxiliaryPoint(endName, endX, endY, scope)
            : AddGeneratedPoint(endName, endX, endY, endPointCode == null ? null : Text(endPointCode), scope,
                isOffsetTargeted: endOffsetTarget != null);
        var pathPoints = new List<Point> { start };
        if (surface?.SurfaceVertices is { Count: >= 2 } vertices && Math.Abs(endX - startX) > 1e-12)
        {
            IEnumerable<SurfaceVertex> interior = endX > startX
                ? vertices.OrderBy(vertex => vertex.X)
                : vertices.OrderByDescending(vertex => vertex.X);
            foreach (SurfaceVertex vertex in interior.Where(vertex => endX > startX
                         ? vertex.X > startX + 1e-12 && vertex.X < endX - 1e-12
                         : vertex.X < startX - 1e-12 && vertex.X > endX + 1e-12))
            {
                string helperName = NewSurfaceHelperName(nodeId);
                var helper = new Point(helperName, vertex.X, vertex.Y - depth, null);
                _intersectionHelperPoints[helperName] = helper;
                _result.AuxiliaryLinkPoints.Add(helper);
                pathPoints.Add(helper);
            }
        }
        pathPoints.Add(end);
        var segments = Enumerable.Range(0, pathPoints.Count - 1)
            .Select(index => new Link(pathPoints[index].Name, pathPoints[index + 1].Name, ""))
            .ToList();
        var composite = new Link(start.Name, end.Name, linkCode) { PathPoints = pathPoints.Skip(1).SkipLast(1).ToList() };
        if (isAuxiliary)
            AddGeneratedAuxiliaryLinks(nodeId, segments, composite);
        else
        {
            AddLink(linkId, composite, nodeId);
            _auxiliaryLinkSegmentsByProducerId[nodeId] = segments;
            _auxiliaryLinkSegmentsByProducerId[linkId] = segments;
        }
    }

    private double SurfaceLinkX(string? targetName, string expression, string nodeId, Scope scope)
    {
        if (_isLayoutMode || string.IsNullOrWhiteSpace(targetName)) return Eval(expression, scope);
        if (!_targets.TryGetValue(targetName, out Target? target) || target.Offset is not double offset)
            throw new GraphException(nodeId, $"offset target '{targetName}' is not enabled or available");
        return offset;
    }

    private Target SurfaceTargetForLink(string targetName, string nodeId)
    {
        if (string.IsNullOrWhiteSpace(targetName) || !_targets.TryGetValue(targetName, out Target? target))
            throw new GraphException(nodeId, $"surface target '{targetName}' is not enabled or available");
        return target;
    }

    private string NewSurfaceHelperName(string nodeId)
    {
        for (int suffix = 1; ; suffix++)
        {
            string name = $"{nodeId}_profile_{suffix}";
            bool used = _intersectionHelperPoints.ContainsKey(name) ||
                _result.Points.Concat(_result.AuxiliaryPoints).Concat(_result.AuxiliaryLinkPoints).Any(point =>
                    string.Equals(point.Name, name, StringComparison.OrdinalIgnoreCase));
            if (!used) return name;
        }
    }

    private void AddGeneratedAuxiliaryLinks(string producerId, IReadOnlyList<Link> segments, Link? composite = null)
    {
        if (segments.Count == 0) throw new GraphException(producerId, "an auxiliary link needs at least one segment");

        string? linkId = _auxiliaryLinkOutputs
            .Where(output => string.Equals(output.ProducerId, producerId, StringComparison.OrdinalIgnoreCase))
            .Select(output => output.Id)
            .SingleOrDefault() ?? throw new GraphException(producerId, "auxiliary link id was not allocated");

        Link output = composite ?? segments[0];
        AddLink(linkId, output, isAuxiliary: true);
        _linksById[producerId] = output;

        _auxiliaryLinkSegmentsByProducerId[producerId] = segments.ToList();
        _auxiliaryLinkSegmentsById[linkId] = segments.ToList();
        _auxiliaryLinkCompositeByProducerId[producerId] = output;
        _auxiliaryLinkCompositeByProducerId[linkId] = output;
        _auxiliaryLinkIds.Add(producerId);
    }

    private void AddCurve(AuxiliaryCurveNode node, Scope scope)
    {
        try
        {
            List<Point> points = BuildCurvePoints(node.Id, node.CreationType,
            PointReference(node, "StartPoint", node.StartPoint, scope) ?? "",
            PointReference(node, "CenterPoint", node.CenterPoint, scope) ?? "",
            PointReference(node, "ArcPoint", node.ArcPoint, scope) ?? "",
            PointReference(node, "EndPoint", node.EndPoint, scope) ?? "",
            node.ArcTessellation, node.MidOrdinate, null, scope, isAuxiliary: true);
        var links = new List<Link>();
        for (int i = 0; i < points.Count - 1; i++)
        {
            var link = new Link(points[i].Name, points[i + 1].Name, "");
            links.Add(link);
        }
        _auxiliaryCurveSegments[node.Id] = links;
        if (links.Count > 0)
        {
            var composite = new Link(points[0].Name, points[^1].Name, "")
            {
                PathPoints = points.Skip(1).SkipLast(1).ToList(),
                IsCurve = true
            };
            AddGeneratedAuxiliaryLinks(node.Id, links, composite);
        }
        }
        catch (GraphException ex)
        {
            _invalidLinkIds.Add(node.Id);
            _result.ExecutionIssues.Add(new ExecutionIssue(node.Id, ex.Message));
        }
    }

    private void AddCurve(CurveNode node, Scope scope)
    {
        try
        {
            List<Point> points = BuildCurvePoints(node.Id, node.CreationType,
            PointReference(node, "StartPoint", node.StartPoint, scope) ?? "",
            PointReference(node, "CenterPoint", node.CenterPoint, scope) ?? "",
            PointReference(node, "ArcPoint", node.ArcPoint, scope) ?? "",
            PointReference(node, "EndPoint", node.EndPoint, scope) ?? "",
            node.ArcTessellation, node.MidOrdinate, node.PointCode, scope, isAuxiliary: false);
        string code = Text(node.Code);
        var segments = new List<Link>();
        for (int i = 0; i < points.Count - 1; i++)
            segments.Add(new Link(points[i].Name, points[i + 1].Name, code));
        var composite = new Link(points[0].Name, points[^1].Name, code)
        {
            PathPoints = points.Skip(1).SkipLast(1).ToList(),
            IsCurve = true
        };
        string linkId = node.LinkId ?? node.Id;
        AddLink(linkId, composite, node.Id);
        _auxiliaryLinkSegmentsByProducerId[node.Id] = segments;
        _auxiliaryLinkSegmentsByProducerId[linkId] = segments;
        }
        catch (GraphException ex)
        {
            _invalidLinkIds.Add(node.Id);
            if (!string.IsNullOrWhiteSpace(node.LinkId)) _invalidLinkIds.Add(node.LinkId);
            _result.ExecutionIssues.Add(new ExecutionIssue(node.Id, ex.Message));
        }
    }

    private void AddDaylightRounding(DaylightRoundingNode node, Scope scope)
    {
        string sourceId = LinkReference(node, "DaylightLink", node.DaylightLink, scope)
            ?? throw new GraphException(node.Id, "daylight link is required");
        if (_invalidLinkIds.Contains(sourceId)) throw new GraphException(node.Id, $"daylight link '{sourceId}' is invalid");
        Target surface = SurfaceTargetForLink(node.SurfaceTarget, node.Id);
        List<Link> segments = GetLinkSegments(sourceId, node.Id).ToList();
        var sourcePoints = new List<Point> { LookupPoint(segments[0].Start) };
        sourcePoints.AddRange(segments.Select(segment => LookupPoint(segment.End)));
        List<SurfaceVertex> profile = SurfaceVertices(surface);
        if (profile.Count < 2) throw new GraphException(node.Id, "target surface has no usable profile");

        double parameter = Eval(node.RoundParameter, scope);
        if (!double.IsFinite(parameter) || parameter <= 0)
            throw new GraphException(node.Id, "Round Parameter must be a positive finite number");
        double count = Eval(node.Tessellation, scope);
        if (!double.IsFinite(count) || count is < 2 or > 100 || count != Math.Truncate(count))
            throw new GraphException(node.Id, "Tessellation must be an integer between 2 and 100");
        int tessellation = (int)count;

        (Point A, Point B, double T, int SurfaceIndex)? hit = null;
        for (int i = 0; i < sourcePoints.Count - 1 && hit == null; i++)
        {
            Point a = sourcePoints[i], b = sourcePoints[i + 1];
            if (Math.Abs(a.Y - SurfaceElevationAt(surface, a.X)) <= 1e-8) { hit = (a, b, 0, -1); break; }
            if (Math.Abs(b.Y - SurfaceElevationAt(surface, b.X)) <= 1e-8) { hit = (a, b, 1, -1); break; }
            for (int j = 0; j < profile.Count - 1; j++)
            {
                var c = new Point("surface-start", profile[j].X, profile[j].Y, null);
                var d = new Point("surface-end", profile[j + 1].X, profile[j + 1].Y, null);
                if (!TryIntersect(a, b, c, d, false, false, false, false, out double x, out double y)) continue;
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double t = Math.Abs(dx) >= Math.Abs(dy) ? (x - a.X) / dx : (y - a.Y) / dy;
                hit = (a, b, Math.Clamp(t, 0, 1), j);
                break;
            }
        }
        if (hit is not { } crossing) throw new GraphException(node.Id, "daylight link does not intersect the target surface");

        double cornerX = crossing.A.X + (crossing.B.X - crossing.A.X) * crossing.T;
        double cornerY = crossing.A.Y + (crossing.B.Y - crossing.A.Y) * crossing.T;
        Point roadPoint = sourcePoints.OrderByDescending(point => Hypotenuse(point.X - cornerX, point.Y - cornerY)).First();
        double direction = cornerX >= roadPoint.X ? 1 : -1;
        int profileIndex = crossing.SurfaceIndex >= 0
            ? crossing.SurfaceIndex
            : SurfaceSegmentAt(profile, cornerX, direction);
        Point start;
        Point end;
        var path = new List<Point>();
        if (node.RoundOption == "Arc Rounding")
        {
            var rounding = BuildArcRounding(node, crossing, profile, profileIndex, direction, parameter,
                node.StartPointCode == null ? null : Text(node.StartPointCode),
                node.EndPointCode == null ? null : Text(node.EndPointCode));
            start = rounding.Start;
            end = rounding.End;
            path.Add(start);
            for (int i = 1; i < tessellation; i++)
            {
                (double x, double y) = PointOnArc(start, end, rounding.Center, (double)i / tessellation);
                path.Add(new Point($"{node.Id}_round_{i}", x, y, null));
            }
        }
        else
        {
            double roadLength = Hypotenuse(roadPoint.X - cornerX, roadPoint.Y - cornerY);
            if (roadLength <= 1e-10) throw new GraphException(node.Id, "daylight link is degenerate at the surface intersection");
            double ux = (roadPoint.X - cornerX) / roadLength, uy = (roadPoint.Y - cornerY) / roadLength;
            SurfaceVertex surfaceA = profile[profileIndex], surfaceB = profile[profileIndex + 1];
            double vx = (surfaceB.X - surfaceA.X) * direction, vy = (surfaceB.Y - surfaceA.Y) * direction;
            double surfaceLength = Hypotenuse(vx, vy);
            if (surfaceLength <= 1e-10) throw new GraphException(node.Id, "target surface has no usable tangent at the intersection");
            vx /= surfaceLength;
            vy /= surfaceLength;
            double angle = Math.Acos(Math.Clamp(ux * vx + uy * vy, -1, 1));
            if (angle <= 1e-6 || Math.PI - angle <= 1e-6)
                throw new GraphException(node.Id, "daylight link and target surface do not form a rounding angle");
            double tangent = node.RoundBy == "By Radius" ? parameter / Math.Tan(angle / 2) : parameter;
            tangent = Math.Min(tangent, roadLength * 0.95);
            double surfaceSegmentLength = direction > 0
                ? Hypotenuse(surfaceB.X - cornerX, surfaceB.Y - cornerY)
                : Hypotenuse(surfaceA.X - cornerX, surfaceA.Y - cornerY);
            tangent = Math.Min(tangent, surfaceSegmentLength);
            if (!double.IsFinite(tangent) || tangent <= 1e-10)
                throw new GraphException(node.Id, "rounding parameter produces a degenerate curve");
            start = new Point(node.StartPointName, cornerX + ux * tangent, cornerY + uy * tangent,
                node.StartPointCode == null ? null : Text(node.StartPointCode));
            end = new Point(node.EndPointName, cornerX + vx * tangent, cornerY + vy * tangent,
                node.EndPointCode == null ? null : Text(node.EndPointCode));
            path.Add(start);
            for (int i = 1; i < tessellation; i++)
            {
                (double x, double y) = PointOnParabola(start, end, parameter, (double)i / tessellation);
                path.Add(new Point($"{node.Id}_round_{i}", x, y, null));
            }
        }
        path.Add(end);
        Point outputStart = AddGeneratedPoint(node.StartPointName, start.X, start.Y, start.Code, scope);
        Point outputEnd = AddGeneratedPoint(node.EndPointName, end.X, end.Y, end.Code, scope);
        path[0] = outputStart;
        path[^1] = outputEnd;
        AddLink(node.LinkId ?? node.Id, new Link(outputStart.Name, outputEnd.Name, Text(node.Code))
        {
            PathPoints = path.Skip(1).SkipLast(1).ToList(),
            IsCurve = true
        }, node.Id);
    }

    private static (Point Start, Point End, Point Center) BuildArcRounding(DaylightRoundingNode node,
        (Point A, Point B, double T, int SurfaceIndex) crossing, IReadOnlyList<SurfaceVertex> profile,
        int firstSurfaceSegment, double direction, double parameter, string? startCode, string? endCode)
    {
        double sourceDx = crossing.B.X - crossing.A.X, sourceDy = crossing.B.Y - crossing.A.Y;
        double sourceLengthSquared = sourceDx * sourceDx + sourceDy * sourceDy;
        if (sourceLengthSquared <= 1e-20) throw new GraphException(node.Id, "daylight link is degenerate at the surface intersection");
        Point roadwardPoint = crossing.T >= 0.5 ? crossing.A : crossing.B;
        IEnumerable<int> segmentIndices = direction > 0
            ? Enumerable.Range(firstSurfaceSegment, profile.Count - firstSurfaceSegment - 1)
            : Enumerable.Range(0, firstSurfaceSegment + 1).Reverse();
        double preferredSweep = Math.PI / 2;
        bool hasPreferredSweep = false;

        foreach (int index in segmentIndices)
        {
            SurfaceVertex a = profile[index], b = profile[index + 1];
            double vx = (b.X - a.X) * direction, vy = (b.Y - a.Y) * direction;
            double surfaceLength = Hypotenuse(vx, vy);
            if (surfaceLength <= 1e-10) continue;
            vx /= surfaceLength;
            vy /= surfaceLength;

            double sx = b.X - a.X, sy = b.Y - a.Y;
            double denominator = Cross(sourceDx, sourceDy, sx, sy);
            if (Math.Abs(denominator) <= 1e-12) continue;
            double qx = a.X - crossing.A.X, qy = a.Y - crossing.A.Y;
            double sourceT = Cross(qx, qy, sx, sy) / denominator;
            double cornerX = crossing.A.X + sourceT * sourceDx;
            double cornerY = crossing.A.Y + sourceT * sourceDy;
            double ux = roadwardPoint.X - cornerX, uy = roadwardPoint.Y - cornerY;
            double roadLength = Hypotenuse(ux, uy);
            if (roadLength <= 1e-10) continue;
            ux /= roadLength;
            uy /= roadLength;
            if (ux * direction >= 0) continue;

            double angle = Math.Acos(Math.Clamp(ux * vx + uy * vy, -1, 1));
            double sweep = Math.PI - angle;
            if (sweep <= 1e-6 || angle <= 1e-6) continue;
            if (!hasPreferredSweep)
            {
                preferredSweep = sweep;
                hasPreferredSweep = true;
            }
            double radius = node.RoundBy == "By Radius" ? parameter : parameter / sweep;
            double tangent = radius * Math.Tan(sweep / 2);
            if (!double.IsFinite(radius) || radius <= 0 || !double.IsFinite(tangent) || tangent <= 1e-10) continue;

            double startX = cornerX + ux * tangent, startY = cornerY + uy * tangent;
            double sourcePointT = ((startX - crossing.A.X) * sourceDx + (startY - crossing.A.Y) * sourceDy) / sourceLengthSquared;
            if (sourcePointT < -1e-9 || sourcePointT > crossing.T + 1e-9) continue;

            double endX = cornerX + vx * tangent, endY = cornerY + vy * tangent;
            double surfaceLengthSquared = sx * sx + sy * sy;
            double surfacePointT = ((endX - a.X) * sx + (endY - a.Y) * sy) / surfaceLengthSquared;
            if (surfacePointT < -1e-9 || surfacePointT > 1 + 1e-9) continue;

            double bx = ux + vx, by = uy + vy;
            double bisectorLength = Hypotenuse(bx, by);
            if (bisectorLength <= 1e-10) continue;
            double centerDistance = radius / Math.Sin(angle / 2);
            var center = new Point("round-center", cornerX + bx / bisectorLength * centerDistance,
                cornerY + by / bisectorLength * centerDistance, null);
            var start = new Point(node.StartPointName, startX, startY, startCode);
            var end = new Point(node.EndPointName, endX, endY, endCode);
            return (start, end, center);
        }

        double travelX = crossing.T >= 0.5 ? sourceDx : -sourceDx;
        double travelY = crossing.T >= 0.5 ? sourceDy : -sourceDy;
        double travelLength = Hypotenuse(travelX, travelY);
        travelX /= travelLength;
        travelY /= travelLength;
        SurfaceVertex tangentStart = profile[firstSurfaceSegment], tangentEnd = profile[firstSurfaceSegment + 1];
        double targetX = (tangentEnd.X - tangentStart.X) * direction;
        double targetY = (tangentEnd.Y - tangentStart.Y) * direction;
        double targetLength = Hypotenuse(targetX, targetY);
        if (targetLength <= 1e-10) throw new GraphException(node.Id, "target surface has no usable tangent at the intersection");
        targetX /= targetLength;
        targetY /= targetLength;
        double turn = (-travelY) * targetX - (-travelX) * targetY >= 0 ? 1 : -1;
        double normalX = -travelY * turn, normalY = travelX * turn;
        const int sweepSamples = 720;
        foreach (double sweep in Enumerable.Range(0, sweepSamples)
                     .Select(sample => 0.01 + (Math.PI - 0.02) * sample / (sweepSamples - 1))
                     .OrderBy(candidate => Math.Abs(candidate - preferredSweep)))
        {
            double radius = node.RoundBy == "By Radius" ? parameter : parameter / sweep;
            double dx = radius * (Math.Sin(sweep) * travelX + (1 - Math.Cos(sweep)) * normalX);
            double dy = radius * (Math.Sin(sweep) * travelY + (1 - Math.Cos(sweep)) * normalY);
            var translatedStart = new Point("translated-start", crossing.A.X + dx, crossing.A.Y + dy, null);
            var translatedEnd = new Point("translated-end", crossing.B.X + dx, crossing.B.Y + dy, null);
            foreach (int index in segmentIndices)
            {
                SurfaceVertex a = profile[index], b = profile[index + 1];
                var surfaceStart = new Point("surface-start", a.X, a.Y, null);
                var surfaceEnd = new Point("surface-end", b.X, b.Y, null);
                if (!TryIntersect(translatedStart, translatedEnd, surfaceStart, surfaceEnd,
                        false, false, false, false, out double endX, out double endY)) continue;

                double translatedT = ((endX - translatedStart.X) * sourceDx + (endY - translatedStart.Y) * sourceDy)
                    / sourceLengthSquared;
                double startT = translatedT;
                if (startT < -1e-9 || startT > crossing.T + 1e-9) continue;

                double startX = crossing.A.X + startT * sourceDx;
                double startY = crossing.A.Y + startT * sourceDy;
                var start = new Point(node.StartPointName, startX, startY, startCode);
                var end = new Point(node.EndPointName, endX, endY, endCode);
                var center = new Point("round-center", startX + normalX * radius, startY + normalY * radius, null);
                return (start, end, center);
            }
        }

        throw new GraphException(node.Id, "rounding parameter does not fit the daylight link and target surface");
    }

    private static List<SurfaceVertex> SurfaceVertices(Target target)
    {
        if (target.SurfaceVertices is { Count: >= 2 } vertices) return vertices.OrderBy(vertex => vertex.X).ToList();
        if (target.SurfaceElevation is not double elevation) return [];
        return [new SurfaceVertex(Guid.NewGuid(), -10000, elevation), new SurfaceVertex(Guid.NewGuid(), 10000, elevation)];
    }

    private static int SurfaceSegmentAt(IReadOnlyList<SurfaceVertex> profile, double x, double direction)
    {
        const double tolerance = 1e-9;
        int[] containing = Enumerable.Range(0, profile.Count - 1)
            .Where(index => x >= profile[index].X - tolerance && x <= profile[index + 1].X + tolerance)
            .ToArray();
        if (containing.Length == 0) return x < profile[0].X ? 0 : profile.Count - 2;

        return containing.OrderBy(index => direction > 0
            ? Math.Abs(profile[index].X - x)
            : Math.Abs(profile[index + 1].X - x)).First();
    }

    private List<Point> BuildCurvePoints(string nodeId, string creationType, string startPointName, string centerPointName,
        string arcPointName, string endPointName, string tessellationExpression, string midOrdinateExpression,
        string? pointCode, Scope scope, bool isAuxiliary)
    {
        Point start = Find(startPointName, scope);
        Point end = Find(endPointName, scope);
        if (!start.IsValid) throw new GraphException(nodeId, $"start point '{start.Name}' is invalid");
        if (!end.IsValid) throw new GraphException(nodeId, $"end point '{end.Name}' is invalid");
        double tessellation = Eval(tessellationExpression, scope);
        if (!double.IsFinite(tessellation) || tessellation is < 2 or > 100 || tessellation != Math.Truncate(tessellation))
            throw new GraphException(nodeId, "Arc Tessellation must be an integer between 2 and 100");
        int segments = (int)tessellation;
        Point? center = creationType == "Arc: General" ? Find(centerPointName, scope) : null;
        Point? through = creationType == "Arc: Three Points" ? Find(arcPointName, scope) : null;
        if (center != null && !center.IsValid) throw new GraphException(nodeId, $"center point '{center.Name}' is invalid");
        if (through != null && !through.IsValid) throw new GraphException(nodeId, $"arc point '{through.Name}' is invalid");
        double midOrdinate = creationType == "Parabola: General" ? Eval(midOrdinateExpression, scope) : 0;
        if (center != null)
        {
            double startRadius = Hypotenuse(start.X - center.X, start.Y - center.Y);
            double endRadius = Hypotenuse(end.X - center.X, end.Y - center.Y);
            if (Math.Abs(startRadius - endRadius) > 1e-9 * Math.Max(1, Math.Max(startRadius, endRadius)))
                throw new GraphException(nodeId, "start and end points must be equidistant from the center point");
        }
        var points = new List<Point> { start };
        for (int i = 1; i < segments; i++)
        {
            double t = (double)i / segments;
            (double x, double y) = creationType switch
            {
                "Arc: General" => PointOnArc(start, end, center!, t),
                "Arc: Three Points" => PointOnThreePointArc(start, end, through!, t),
                "Parabola: General" => PointOnParabola(start, end, midOrdinate, t),
                _ => throw new GraphException(nodeId, $"unknown curve creation type '{creationType}'")
            };
            string generatedName = $"{nodeId}_curve_{i}";
            var internalPoint = new Point(generatedName, x, y, pointCode == null ? null : Text(pointCode));
            _intersectionHelperPoints[generatedName] = internalPoint;
            points.Add(internalPoint);
        }
        points.Add(end);
        return points;
    }

    private void AddIntersection(AuxiliaryIntersectionNode node, Scope scope)
    {
        try
        {
            (double x, double y) = CalculateIntersection(ResolveIntersectionReferences(node, scope), scope);
            Point point = AddAuxiliaryPoint(GraphEditor.PointOutputId(node), x, y, scope);
            scope.Points[node.Id] = point;
        }
        catch (GraphException ex)
        {
            string message = IntersectionErrorMessage(ex);
            AddInvalidPoint(GraphEditor.PointOutputId(node), scope, isAuxiliary: true, error: message,
                nodeId: node.Id);
            _result.ExecutionIssues.Add(new ExecutionIssue(node.Id, message));
        }
    }

    private void AddIntersectionPoint(IntersectionPointNode node, Scope scope)
    {
        try
        {
            (double x, double y) = CalculateIntersection(ResolveIntersectionReferences(ToAuxiliaryIntersection(node), scope), scope);
            Point point = AddGeneratedPoint(GraphEditor.PointOutputId(node), x, y, node.Code == null ? null : Text(node.Code), scope);
            scope.Points[node.Id] = point;
        }
        catch (GraphException ex)
        {
            string message = IntersectionErrorMessage(ex);
            AddInvalidPoint(GraphEditor.PointOutputId(node), scope, isAuxiliary: false, error: message,
                nodeId: node.Id, code: node.Code == null ? null : Text(node.Code));
            _result.ExecutionIssues.Add(new ExecutionIssue(node.Id, message));
        }
    }

    private static AuxiliaryIntersectionNode ToAuxiliaryIntersection(IntersectionPointNode node) => new()
    {
        Id = node.Id,
        DataInputs = node.DataInputs,
        DataInputPorts = node.DataInputPorts,
        DataInputConnections = node.DataInputConnections,
        IntersectionType = node.IntersectionType,
        Link1 = node.Link1,
        Link2 = node.Link2,
        ExtendLink1 = node.ExtendLink1,
        ExtendLink2 = node.ExtendLink2,
        Link = node.Link,
        Point = node.Point,
        IntersectionSlope = node.IntersectionSlope,
        ExtendLink = node.ExtendLink,
        ExtendSlope = node.ExtendSlope,
        ReverseSlope = node.ReverseSlope,
        Point1 = node.Point1,
        Slope1 = node.Slope1,
        Point2 = node.Point2,
        Slope2 = node.Slope2,
        ExtendSlope1 = node.ExtendSlope1,
        ExtendSlope2 = node.ExtendSlope2,
        ReverseSlope1 = node.ReverseSlope1,
        ReverseSlope2 = node.ReverseSlope2
    };

    private AuxiliaryIntersectionNode ResolveIntersectionReferences(AuxiliaryIntersectionNode node, Scope scope) => node with
    {
        Link1 = LinkReference(node, "Link1", node.Link1, scope),
        Link2 = LinkReference(node, "Link2", node.Link2, scope),
        Link = LinkReference(node, "Link", node.Link, scope),
        Point = PointReference(node, "Point", node.Point, scope),
        Point1 = PointReference(node, "Point1", node.Point1, scope),
        Point2 = PointReference(node, "Point2", node.Point2, scope)
    };

    private (double X, double Y) CalculateIntersection(AuxiliaryIntersectionNode node, Scope scope) =>
        node.IntersectionType switch
        {
            "Intersection: Two Links" => IntersectLinks(node),
            "Intersection: Link and Point Slope" => IntersectLinkAndSlope(node, scope),
            "Intersection: Two Point Slopes" => IntersectSlopes(node, scope),
            _ => throw new GraphException(node.Id, $"unknown intersection type '{node.IntersectionType}'")
        };

    private static string IntersectionErrorMessage(GraphException error)
    {
        string message = error.Message;
        int separator = message.IndexOf(": ", StringComparison.Ordinal);
        return separator >= 0 ? message[(separator + 2)..] : message;
    }

    private (double X, double Y) IntersectLinks(AuxiliaryIntersectionNode node) =>
        FirstIntersection(node, GetLinkSegments(node.Link1, node.Id), GetLinkSegments(node.Link2, node.Id), node.ExtendLink1, node.ExtendLink2);

    private (double X, double Y) IntersectLinkAndSlope(AuxiliaryIntersectionNode node, Scope scope)
    {
        Point point = Find(node.Point ?? "Origin", scope);
        double slope = EvalSlope(node.IntersectionSlope, scope);
        var slopeSegment = SlopeSegment(point, slope, node.ReverseSlope);
        return FirstIntersection(node, GetLinkSegments(node.Link, node.Id), [slopeSegment], node.ExtendLink, node.ExtendSlope, secondIsRay: true);
    }

    private (double X, double Y) IntersectSlopes(AuxiliaryIntersectionNode node, Scope scope)
    {
        Point p1 = Find(node.Point1 ?? "Origin", scope);
        Point p2 = Find(node.Point2 ?? "Origin", scope);
        Link first = SlopeSegment(p1, EvalSlope(node.Slope1, scope), node.ReverseSlope1);
        Link second = SlopeSegment(p2, EvalSlope(node.Slope2, scope), node.ReverseSlope2);
        return FirstIntersection(node, [first], [second], node.ExtendSlope1, node.ExtendSlope2, firstIsRay: true, secondIsRay: true);
    }

    private (double X, double Y) FirstIntersection(AuxiliaryIntersectionNode node, IReadOnlyList<Link> first, IReadOnlyList<Link> second,
        bool extendFirst, bool extendSecond, bool firstIsRay = false, bool secondIsRay = false)
    {
        for (int firstIndex = 0; firstIndex < first.Count; firstIndex++)
        for (int secondIndex = 0; secondIndex < second.Count; secondIndex++)
        {
            Link a = first[firstIndex];
            Link b = second[secondIndex];
            Point a1 = LookupPoint(a.Start), a2 = LookupPoint(a.End);
            Point b1 = LookupPoint(b.Start), b2 = LookupPoint(b.End);
            bool extendFirstStart = extendFirst && (firstIsRay || firstIndex == 0);
            bool extendFirstEnd = extendFirst && (firstIsRay || firstIndex == first.Count - 1);
            bool extendSecondStart = extendSecond && (secondIsRay || secondIndex == 0);
            bool extendSecondEnd = extendSecond && (secondIsRay || secondIndex == second.Count - 1);
            if (TryIntersect(a1, a2, b1, b2, extendFirstStart, extendFirstEnd, extendSecondStart, extendSecondEnd,
                    firstIsRay, secondIsRay, out double x, out double y)) return (x, y);
        }
        throw new GraphException(node.Id, "the selected geometry does not intersect with the specified extensions");
    }

    private IReadOnlyList<Link> GetLinkSegments(string? id, string nodeId)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new GraphException(nodeId, "link is required");
        if (_auxiliaryLinkSegmentsByProducerId.TryGetValue(id, out List<Link>? auxiliarySegments)) return auxiliarySegments;
        if (_auxiliaryLinkSegmentsById.TryGetValue(id, out auxiliarySegments)) return auxiliarySegments;
        if (_auxiliaryCurveSegments.TryGetValue(id, out List<Link>? segments)) return segments;
        if (_linksById.TryGetValue(id, out Link? link))
        {
            if (link.PathPoints is not { Count: > 0 }) return [link];
            var pathPoints = new List<Point> { LookupPoint(link.Start) };
            pathPoints.AddRange(link.PathPoints);
            pathPoints.Add(LookupPoint(link.End));
            return Enumerable.Range(0, pathPoints.Count - 1)
                .Select(index => new Link(pathPoints[index].Name, pathPoints[index + 1].Name, link.Code))
                .ToList();
        }
        throw new GraphException(nodeId, $"link '{id}' is not defined yet");
    }

    private Link SlopeSegment(Point point, double slope, bool reverseSlope = false)
    {
        string name = $"{point.Name}_slope_{_intersectionHelperPoints.Count + 1}";
        var end = new Point(name, point.X + (reverseSlope ? -1 : 1), point.Y + slope, null);
        _intersectionHelperPoints[name] = end;
        return new Link(point.Name, name, "");
    }

    private static bool TryIntersect(Point a, Point b, Point c, Point d, bool extendFirst, bool extendSecond,
        bool firstIsRay, bool secondIsRay, out double x, out double y)
        => TryIntersect(a, b, c, d, extendFirst, extendFirst, extendSecond, extendSecond,
            firstIsRay, secondIsRay, out x, out y);

    private static bool TryIntersect(Point a, Point b, Point c, Point d,
        bool extendFirstStart, bool extendFirstEnd, bool extendSecondStart, bool extendSecondEnd,
        bool firstIsRay, bool secondIsRay, out double x, out double y)
    {
        double rx = b.X - a.X, ry = b.Y - a.Y;
        double sx = d.X - c.X, sy = d.Y - c.Y;
        double denominator = rx * sy - ry * sx;
        if (Math.Abs(denominator) <= 1e-12) { x = y = 0; return false; }
        double qx = c.X - a.X, qy = c.Y - a.Y;
        double t = (qx * sy - qy * sx) / denominator;
        double u = (qx * ry - qy * rx) / denominator;
        bool firstValid = firstIsRay
            ? extendFirstStart || extendFirstEnd || t >= -1e-9
            : (extendFirstStart || t >= -1e-9) && (extendFirstEnd || t <= 1.000000001);
        bool secondValid = secondIsRay
            ? extendSecondStart || extendSecondEnd || u >= -1e-9
            : (extendSecondStart || u >= -1e-9) && (extendSecondEnd || u <= 1.000000001);
        x = a.X + t * rx;
        y = a.Y + t * ry;
        return firstValid && secondValid && double.IsFinite(x) && double.IsFinite(y);
    }

    private void AddInvalidSurfaceLinkEndpoints(string startName, string endName, Scope scope,
        bool isAuxiliary, string nodeId, string error, string? code = null)
    {
        if (!string.IsNullOrWhiteSpace(startName))
        {
            var start = new Point(startName, scope.Origin.X, scope.Origin.Y, isAuxiliary ? null : code)
            { IsValid = false, Error = error };
            scope.Points[startName] = start;
        }
        if (!string.IsNullOrWhiteSpace(endName))
        {
            var end = new Point(endName, scope.Origin.X, scope.Origin.Y, isAuxiliary ? null : code)
            { IsValid = false, Error = error };
            scope.Points[endName] = end;
        }
        scope.Points[nodeId] = new Point(nodeId, scope.Origin.X, scope.Origin.Y, isAuxiliary ? null : code)
        { IsValid = false, Error = error };
    }

    private Point AddAuxiliaryPoint(string name, double x, double y, Scope scope, string? markName = null,
        bool isValid = true, string? error = null)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new GraphException(name, "point is not a number");
        string uniqueName = UniqueOutputPointName(name, "AP");
        var point = new Point(uniqueName, x, y, null) { MarkName = markName, IsValid = isValid, Error = error };
        _result.AuxiliaryPoints.Add(point);
        scope.Points[name] = point;
        scope.Points[uniqueName] = point;
        return point;
    }

    private void AddInvalidPoint(string name, Scope scope, bool isAuxiliary, string error,
        string nodeId, string? code = null)
    {
        var point = new Point(name, scope.Origin.X, scope.Origin.Y, isAuxiliary ? null : code)
        {
            IsValid = false,
            Error = error
        };
        scope.Points[nodeId] = point;
        scope.Points[name] = point;
    }

    private Point AddGeneratedPoint(string name, double x, double y, string? code, Scope scope,
        bool isOffsetTargeted = false, bool isValid = true, string? error = null)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new GraphException(name, "point is not a number");
        string uniqueName = UniqueOutputPointName(name, "P");
        var point = new Point(uniqueName, x, y, code)
        {
            IsOffsetTargeted = isOffsetTargeted,
            IsValid = isValid,
            Error = error
        };
        _result.Points.Add(point);
        scope.Points[name] = point;
        scope.Points[uniqueName] = point;
        return point;
    }

    private string NewGeneratedPointId() => GraphEditor.NewId(_graph, "P",
        _result.Points.Concat(_result.AuxiliaryPoints).Concat(_result.AuxiliaryLinkPoints).Select(point => point.Name));

    private string NewGeneratedLinkId() => GraphEditor.NewId(_graph, "L",
        _result.LinkIds.Concat(_result.AuxiliaryLinkIds));

    private string NewGeneratedAuxiliaryPointId() => GraphEditor.NewId(_graph, "AP",
        _result.Points.Concat(_result.AuxiliaryPoints).Concat(_result.AuxiliaryLinkPoints).Select(point => point.Name));

    private string UniqueOutputPointName(string requestedName, string prefix)
    {
        bool IsUsed(string name) => _result.Points.Concat(_result.AuxiliaryPoints).Concat(_result.AuxiliaryLinkPoints)
            .Any(point => string.Equals(point.Name, name, StringComparison.OrdinalIgnoreCase));
        return IsUsed(requestedName)
            ? GraphEditor.NewId(_graph, prefix, _result.Points.Concat(_result.AuxiliaryPoints)
                .Concat(_result.AuxiliaryLinkPoints).Select(point => point.Name))
            : requestedName;
    }

    private Point LookupPoint(string name) =>
        _result.Points.Concat(_result.AuxiliaryPoints).Concat(_result.AuxiliaryLinkPoints).FirstOrDefault(point =>
            string.Equals(point.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? _intersectionHelperPoints.GetValueOrDefault(name)
        ?? throw new KeyNotFoundException($"point '{name}' is not defined yet");

    private static (double X, double Y) PointOnArc(Point start, Point end, Point center, double t)
    {
        double startAngle = Math.Atan2(start.Y - center.Y, start.X - center.X);
        double endAngle = Math.Atan2(end.Y - center.Y, end.X - center.X);
        double sweep = PositiveAngle(endAngle - startAngle);
        if (sweep > Math.PI) sweep -= 2 * Math.PI;
        double radius = Hypotenuse(start.X - center.X, start.Y - center.Y);
        double angle = startAngle + sweep * t;
        return (center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
    }

    private static (double X, double Y) PointOnThreePointArc(Point start, Point end, Point through, double t)
    {
        double d = 2 * (start.X * (through.Y - end.Y) + through.X * (end.Y - start.Y) + end.X * (start.Y - through.Y));
        if (Math.Abs(d) <= 1e-12) throw new InvalidOperationException("the three arc points are collinear");
        double startSq = start.X * start.X + start.Y * start.Y;
        double throughSq = through.X * through.X + through.Y * through.Y;
        double endSq = end.X * end.X + end.Y * end.Y;
        double cx = (startSq * (through.Y - end.Y) + throughSq * (end.Y - start.Y) + endSq * (start.Y - through.Y)) / d;
        double cy = (startSq * (end.X - through.X) + throughSq * (start.X - end.X) + endSq * (through.X - start.X)) / d;
        double a0 = Math.Atan2(start.Y - cy, start.X - cx);
        double a1 = Math.Atan2(through.Y - cy, through.X - cx);
        double a2 = Math.Atan2(end.Y - cy, end.X - cx);
        double ccwSweep = PositiveAngle(a2 - a0);
        double sweep = PositiveAngle(a1 - a0) <= ccwSweep + 1e-9 ? ccwSweep : ccwSweep - 2 * Math.PI;
        double radius = Hypotenuse(start.X - cx, start.Y - cy);
        double angle = a0 + sweep * t;
        return (cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));
    }

    private static (double X, double Y) PointOnParabola(Point start, Point end, double midOrdinate, double t)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y;
        double length = Hypotenuse(dx, dy);
        double normalX = length <= 1e-12 ? 0 : -dy / length;
        double normalY = length <= 1e-12 ? 1 : dx / length;
        double bulge = 4 * t * (1 - t) * midOrdinate;
        return (start.X + t * dx + normalX * bulge, start.Y + t * dy + normalY * bulge);
    }

    private static double PositiveAngle(double angle)
    {
        double full = 2 * Math.PI;
        angle %= full;
        return angle < 0 ? angle + full : angle;
    }

    private static double Hypotenuse(double x, double y)
    {
        x = Math.Abs(x);
        y = Math.Abs(y);
        if (x < y) (x, y) = (y, x);
        if (x == 0) return 0;
        double ratio = y / x;
        return x * Math.Sqrt(1 + ratio * ratio);
    }

    /// <summary>A String parameter's name gives its value; any other text is used as written.</summary>
    private string Text(string? text) => text != null && _strings.TryGetValue(text, out var value) ? value : text ?? "";

    private void AddShape(ShapeNode node, Scope scope)
    {
        var links = new List<Link>();
        string[] ids = node.Links.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var connections = GraphEditor.DataInputEdges(node)
            .Where(edge => GraphEditor.IsMultiLinkInput(node, edge.Input))
            .ToList();
        bool hasConnectedLink = connections.Count > 0;
        if (ids.Length == 0 && !hasConnectedLink) return;
        foreach (string id in ids)
        {
            if (_auxiliaryLinkIds.Contains(id))
                throw new InvalidOperationException($"auxiliary link '{id}' cannot be used by a shape");
            links.Add(_linksById.TryGetValue(id, out var link) ? link : throw new KeyNotFoundException($"link '{id}' is not defined yet"));
        }
        foreach (var (_, sourceId, outputPort) in connections)
        {
            if (_auxiliaryLinkIds.Contains(sourceId))
                throw new InvalidOperationException($"auxiliary link '{sourceId}' cannot be used by a shape");
            if (outputPort == OffsetGeometryNode.LinksOutputPin)
            {
                if (!_result.OffsetOutputLinkIds.TryGetValue(sourceId, out List<string>? outputLinkIds))
                    throw new GraphException(node.Id, $"'{sourceId}' has no generated offset links");
                links.AddRange(outputLinkIds.Select(id => FindLink(id)));
            }
            else if (outputPort == LoopGeometryNode.LinksOutputPin)
            {
                if (!_result.LoopOutputLinkIds.TryGetValue(sourceId, out List<string>? outputLinkIds))
                    throw new GraphException(node.Id, $"'{sourceId}' has no generated loop links");
                links.AddRange(outputLinkIds.Select(id => FindLink(id)));
            }
            else
            {
                DataOutput output = EvalDataOutput(sourceId, scope, outputPort);
                links.Add(output.Link ?? throw new GraphException(node.Id, $"'{sourceId}' is not a Link"));
            }
        }
        links = links.Distinct().ToList();
        if (links.Count < 2) throw new InvalidOperationException("a shape needs at least 2 links");
        var shape = new Shape(node.Id, links, Text(node.Code));
        foreach (string internalShapeId in node.InternalShapes)
        {
            Shape internalShape = _result.Shapes.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, internalShapeId, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"internal shape '{internalShapeId}' is not defined yet");
            shape.InternalShapes.Add(internalShape);
        }
        _result.Shapes.Add(shape);
    }

    private void AddPoint(PointNode node, Scope scope, bool isAuxiliary)
    {
        string? fromName = PointReference(node, "From", node.From, scope);
        Point from = fromName == null ? scope.Origin : Find(fromName, scope);
        if (!from.IsValid)
        {
            string message = $"point '{from.Name}' is invalid";
            AddInvalidPoint(GraphEditor.PointOutputId(node), scope, isAuxiliary, message, node.Id,
                isAuxiliary ? null : node.Code == null ? null : Text(node.Code));
            if (!isAuxiliary && node.LinkCode != null)
                _invalidLinkIds.Add(node.LinkId ?? node.Id);
            return;
        }
        (double dx, double dy, bool isOffsetTargeted) = Offset(node, from, scope);
        double x = from.X + dx, y = from.Y + dy;
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new GraphException(node.Id, "point is not a number");

        // Loops and functions reuse ids: keep output names unique.
        string pointId = GraphEditor.PointOutputId(node);
        string name = UniqueOutputPointName(pointId, isAuxiliary ? "AP" : "P");

        var point = new Point(name, x, y, isAuxiliary || node.Code == null ? null : Text(node.Code))
        {
            IsOffsetTargeted = isOffsetTargeted,
            MarkName = node is GetMarkPointNode markPoint ? markPoint.MarkName : null
        };
        if (isAuxiliary) _result.AuxiliaryPoints.Add(point);
        else _result.Points.Add(point);
        scope.Points[node.Id] = point;
        scope.Points[pointId] = point;
        scope.Points[name] = point;

        if (isAuxiliary && node is AuxiliaryPointNode { AddLink: true })
        {
            if (node.From == null && node.DataInputs?.ContainsKey("From") != true)
                throw new GraphException(node.Id, "Add Link needs From");
            AddGeneratedAuxiliaryLinks(node.Id, [new Link(from.Name, name, "")]);
        }
        else if (!isAuxiliary && node.LinkCode != null)
        {
            if (node.From == null && node.DataInputs?.ContainsKey("From") != true)
                throw new GraphException(node.Id, "LinkCode needs From");
            AddLink(node.LinkId ?? node.Id, new Link(from.Name, name, Text(node.LinkCode)), node.Id, isAuxiliary);
        }
    }

    private (double Dx, double Dy, bool IsOffsetTargeted) Offset(PointNode node, Point from, Scope scope)
    {
        double dx;
        double dy;
        double? targetX = null;
        double? targetY = null;
        Target? surfaceTarget = null;
        if (!_isLayoutMode && !string.IsNullOrWhiteSpace(node.OffsetTarget) &&
            _graph.Targets.Contains(node.OffsetTarget, StringComparer.OrdinalIgnoreCase) &&
            _targets.TryGetValue(node.OffsetTarget, out var offsetTarget))
            targetX = offsetTarget.Offset;
        if (!_isLayoutMode && !string.IsNullOrWhiteSpace(node.ElevationTarget) &&
            _graph.Targets.Contains(node.ElevationTarget, StringComparer.OrdinalIgnoreCase) &&
            _targets.TryGetValue(node.ElevationTarget, out var elevationTarget))
            targetY = elevationTarget.Elevation;
        if (!_isLayoutMode && !string.IsNullOrWhiteSpace(node.SurfaceTarget) &&
            _graph.Targets.Contains(node.SurfaceTarget, StringComparer.OrdinalIgnoreCase) &&
            _targets.TryGetValue(node.SurfaceTarget, out var foundSurface))
            surfaceTarget = foundSurface;

        double EvaluateDx() => targetX is double absoluteX
            ? absoluteX - from.X
            : EvalPointValue(node, "Dx", node.Dx, scope);
        double EvaluateDy() => targetY is double absoluteY
            ? absoluteY - from.Y
            : EvalPointValue(node, "Dy", node.Dy, scope);

        string geometry = node.GeometryType == "Delta X and Delta Y" && node.Slope != null ? "Slope and Delta X" : node.GeometryType;
        switch (geometry)
        {
            case "Angle and Delta X":
                dx = EvaluateDx();
                dy = Math.Tan(EvalPointValue(node, "Angle", node.Angle ?? "0", scope)) * dx;
                break;
            case "Angle and Delta Y":
                dy = EvaluateDy();
                double tangent = Math.Tan(EvalPointValue(node, "Angle", node.Angle ?? "0", scope));
                dx = Math.Abs(tangent) < double.Epsilon ? 0 : dy / tangent;
                break;
            case "Angle and Distance":
                double angle = EvalPointValue(node, "Angle", node.Angle ?? "0", scope);
                double distance = EvalPointValue(node, "Distance", node.Distance ?? "0", scope);
                dx = Math.Cos(angle) * distance;
                dy = Math.Sin(angle) * distance;
                break;
            case "Interpolate Point":
                string? destinationName = PointReference(node, "DestinationPoint", node.DestinationPoint ?? node.ReferencePoint, scope);
                Point destination = destinationName == null ? from : Find(destinationName, scope);
                double factor = EvalPointValue(node, "InterpolateParameter", node.InterpolateParameter ?? "0.5", scope);
                dx = (destination.X - from.X) * factor;
                dy = (destination.Y - from.Y) * factor;
                break;
            case "Delta X on Surface":
                dx = EvaluateDx();
                dy = _isLayoutMode
                    ? EvaluateDy()
                    : surfaceTarget == null
                        ? throw new GraphException(node.Id, $"surface target '{node.SurfaceTarget}' is not enabled or available")
                        : SurfaceElevationAt(surfaceTarget, from.X + dx) - from.Y;
                break;
            case "Slope and Delta X":
                dx = EvaluateDx();
                dy = EvalPointValue(node, "Slope", node.Slope ?? "0", scope, isSlope: true) * Math.Abs(dx);
                break;
            case "Slope to Surface":
                double surfaceSlope = EvalPointValue(node, "Slope", node.Slope ?? "0", scope, isSlope: true);
                if (_isLayoutMode)
                {
                    dx = EvaluateDx();
                    dy = surfaceSlope * Math.Abs(dx);
                }
                else
                {
                    if (surfaceTarget == null) throw new GraphException(node.Id, $"surface target '{node.SurfaceTarget}' is not enabled or available");
                    (dx, dy) = IntersectSurface(surfaceTarget, from, surfaceSlope, node.ReverseSlopeDirection);
                }
                break;
            case "Slope and Delta Y":
                dy = EvaluateDy();
                double slope = EvalPointValue(node, "Slope", node.Slope ?? "0", scope, isSlope: true);
                dx = Math.Abs(slope) < double.Epsilon ? 0 : dy / slope * (node.ReverseSlopeDirection ? -1 : 1);
                break;
            default:
                dx = EvaluateDx();
                dy = EvaluateDy();
                break;
        }
        if (targetX is double absoluteOffset) dx = absoluteOffset - from.X;
        if (targetY is double absoluteElevation) dy = absoluteElevation - from.Y;
        return (dx, dy, targetX.HasValue);
    }

    private static double SurfaceElevationAt(Target target, double x)
    {
        List<SurfaceVertex> vertices = target.SurfaceVertices?.OrderBy(vertex => vertex.X).ToList() ?? [];
        if (vertices.Count < 2)
            return target.SurfaceElevation ?? throw new InvalidOperationException("surface target has no profile or elevation");

        if (x < vertices[0].X)
            return Extrapolate(vertices[0], FindDistinctX(vertices, 0, 1), x);
        if (x > vertices[^1].X)
            return Extrapolate(vertices[^1], FindDistinctX(vertices, vertices.Count - 1, -1), x);

        var exactX = vertices.Where(vertex => Math.Abs(vertex.X - x) <= 1e-12).ToList();
        if (exactX.Count > 1) return exactX.Max(vertex => vertex.Y);

        for (int i = 0; i < vertices.Count - 1; i++)
        {
            SurfaceVertex a = vertices[i], b = vertices[i + 1];
            double dx = b.X - a.X;
            if (Math.Abs(dx) <= 1e-12 || x < a.X || x > b.X) continue;
            return a.Y + (b.Y - a.Y) * ((x - a.X) / dx);
        }

        return vertices.First(vertex => Math.Abs(vertex.X - x) <= 1e-12).Y;
    }

    private static SurfaceVertex FindDistinctX(IReadOnlyList<SurfaceVertex> vertices, int start, int step)
    {
        SurfaceVertex origin = vertices[start];
        for (int i = start + step; i >= 0 && i < vertices.Count; i += step)
            if (Math.Abs(vertices[i].X - origin.X) > 1e-12) return vertices[i];
        return origin;
    }

    private static double Extrapolate(SurfaceVertex a, SurfaceVertex b, double x) =>
        Math.Abs(b.X - a.X) <= 1e-12 ? a.Y : a.Y + (b.Y - a.Y) * ((x - a.X) / (b.X - a.X));

    private static (double Dx, double Dy) IntersectSurface(Target target, Point from, double slope, bool reverseDirection)
    {
        double direction = reverseDirection ? -1 : 1;
        List<SurfaceVertex> vertices = target.SurfaceVertices?.OrderBy(vertex => vertex.X).ToList() ?? [];
        if (vertices.Count < 2)
        {
            double elevation = target.SurfaceElevation
                ?? throw new InvalidOperationException("surface target has no profile or elevation");
            if (Math.Abs(slope) <= 1e-12)
            {
                if (Math.Abs(from.Y - elevation) <= 1e-9) return (0, 0);
                throw new InvalidOperationException("slope does not intersect the surface target");
            }
            double distance = (elevation - from.Y) / slope;
            if (distance < -1e-9) throw new InvalidOperationException("slope does not reach the surface in its direction");
            distance = Math.Max(0, distance);
            return (direction * distance, slope * distance);
        }

        if (Math.Abs(SurfaceElevationAt(target, from.X) - from.Y) <= 1e-9) return (0, 0);

        int firstNonVertical = Enumerable.Range(0, vertices.Count - 1)
            .FirstOrDefault(index => Math.Abs(vertices[index + 1].X - vertices[index].X) > 1e-12, -1);
        int lastNonVertical = Enumerable.Range(0, vertices.Count - 1).Reverse()
            .FirstOrDefault(index => Math.Abs(vertices[index + 1].X - vertices[index].X) > 1e-12, -1);
        double nearestDistance = double.PositiveInfinity;

        for (int i = 0; i < vertices.Count - 1; i++)
        {
            SurfaceVertex a = vertices[i], b = vertices[i + 1];
            double segmentDx = b.X - a.X;
            if (Math.Abs(segmentDx) <= 1e-12)
            {
                double distance = (a.X - from.X) / direction;
                double y = from.Y + slope * distance;
                if (distance >= -1e-9 && y >= Math.Min(a.Y, b.Y) - 1e-9 && y <= Math.Max(a.Y, b.Y) + 1e-9)
                    nearestDistance = Math.Min(nearestDistance, Math.Max(0, distance));
                continue;
            }

            double profileSlope = (b.Y - a.Y) / segmentDx;
            double denominator = slope - profileSlope * direction;
            double intercept = a.Y - profileSlope * a.X;
            if (Math.Abs(denominator) <= 1e-12) continue;
            double distanceAlongRay = (profileSlope * from.X + intercept - from.Y) / denominator;
            if (distanceAlongRay < -1e-9) continue;
            double x = from.X + direction * distanceAlongRay;
            double minX = Math.Min(a.X, b.X), maxX = Math.Max(a.X, b.X);
            if (i == firstNonVertical) minX = double.NegativeInfinity;
            if (i == lastNonVertical) maxX = double.PositiveInfinity;
            if (x < minX - 1e-9 || x > maxX + 1e-9) continue;
            nearestDistance = Math.Min(nearestDistance, Math.Max(0, distanceAlongRay));
        }

        if (!double.IsFinite(nearestDistance))
            throw new InvalidOperationException("slope does not intersect the surface in its direction");
        return (direction * nearestDistance, slope * nearestDistance);
    }

    private double EvalPointValue(PointNode node, string field, string expression, Scope scope, bool isSlope = false)
    {
        if (node.ValueInputs?.TryGetValue(field, out string? sourceId) == true)
        {
            DataOutput value = EvalDataOutput(sourceId, scope, node.ValueInputPorts?.GetValueOrDefault(field));
            if (value.Type != DataType.Number)
                throw new GraphException(node.Id, $"{field} input source '{sourceId}' is not numeric");
            return value.Number;
        }
        return isSlope ? EvalSlope(expression, scope) : Eval(expression, scope);
    }

    private double EvalSetOutput(SetNode source, Scope scope, HashSet<string> active)
    {
        if (scope.ValueOutputs.TryGetValue(source.Id, out double value)) return value;
        if (!active.Add(source.Id)) throw new InvalidOperationException($"cyclic Set Variable calculation at '{source.Id}'");

        try
        {
            if (!_compiled.TryGetValue(source.Value, out var expression))
                _compiled[source.Value] = expression = Expression.Compile(source.Value);
            return expression(name => ResolveSetValue(name, scope, active));
        }
        finally
        {
            active.Remove(source.Id);
        }
    }

    private double ResolveSetValue(string name, Scope scope, HashSet<string> active)
    {
        if (scope.Variables.TryGetValue(name, out double value)) return value;
        if (_constants.TryGetValue(name, out value)) return value;

        var matches = scope.Nodes.Values.OfType<SetNode>()
            .Where(set => string.Equals(set.Variable, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 1) return EvalSetOutput(matches[0], scope, active);
        if (matches.Count > 1) throw new KeyNotFoundException($"ambiguous Set Variable '{name}'");
        return Resolve(name, scope);
    }

    private DataOutput EvalDataOutput(string sourceId, Scope scope, string? outputPort = null)
    {
        if (!scope.Nodes.TryGetValue(sourceId, out var source))
            throw new KeyNotFoundException($"data source '{sourceId}' not found");
        if (!_activeDataOutputs.Add(sourceId))
            throw new InvalidOperationException($"cyclic data connection at '{sourceId}'");
        try
        {
            return source switch
            {
                SetNode set => new DataOutput(DataType.Number,
                    EvalSetOutput(set, scope, new HashSet<string>(StringComparer.OrdinalIgnoreCase))),
                PointNode pointNode when outputPort == PointNode.LinkOutputPin =>
                    new DataOutput(DataType.Element, Link: pointNode is AuxiliaryPointNode
                        ? FindAuxiliaryProducerLink(pointNode.Id)
                        : FindLink(pointNode.LinkId ?? pointNode.Id)),
                LoopGeometryNode loop when outputPort == LoopGeometryNode.LastPointOutputPin =>
                    new DataOutput(DataType.Element, Point: _loopLastPoints.TryGetValue(loop.Id, out Point? lastPoint)
                        ? lastPoint
                        : Find(loop.EndPointName, scope)),
                OffsetGeometryNode offset when outputPort == OffsetGeometryNode.LinksOutputPin =>
                    new DataOutput(DataType.Element, Link: _result.OffsetOutputLinkIds.TryGetValue(offset.Id, out List<string>? offsetLinkIds) &&
                        offsetLinkIds.Count > 0 ? FindLink(offsetLinkIds[0]) : null),
                PointNode pointNode when outputPort is null or PointNode.PointOutputPin =>
                    new DataOutput(DataType.Element, Point: Find(pointNode.Id, scope)),
                PointNode => throw new InvalidOperationException($"'{sourceId}' has no output port '{outputPort}'"),
                AuxiliarySurfaceLinkNode surfaceLink => new DataOutput(DataType.Element, Link: FindAuxiliaryProducerLink(surfaceLink.Id)),
                AuxiliaryCurveNode curve => new DataOutput(DataType.Element, Link: FindAuxiliaryProducerLink(curve.Id)),
                AuxiliaryLinkNode auxiliaryLink => new DataOutput(DataType.Element, Link: FindAuxiliaryProducerLink(auxiliaryLink.Id)),
                LinkNode linkNode => new DataOutput(DataType.Element, Link: FindLink(linkNode switch
                {
                    SurfaceLinkNode surfaceLink => surfaceLink.LinkId ?? surfaceLink.Id,
                    CurveNode curve => curve.LinkId ?? curve.Id,
                    DaylightRoundingNode daylightRounding => daylightRounding.LinkId ?? daylightRounding.Id,
                    FilletArcNode fillet => fillet.LinkId ?? fillet.Id,
                    OffsetGeometryNode offset => offset.LinkId ?? offset.Id,
                    LoopGeometryNode loop => loop.LinkId ?? loop.Id,
                    _ => linkNode.Id
                })),
                PropertyNode property => EvalProperty(property, scope),
                MathNode math => new DataOutput(DataType.Number, Number: EvalMathOutput(math, scope)),
                LogicNode logic => new DataOutput(DataType.Boolean, Boolean: EvalLogicOutput(logic, scope)),
                BaselineNode baseline => new DataOutput(DataType.Number, Number: _baseline.Get(
                    baseline.PropertyForOutputPin(outputPort) ??
                    throw new InvalidOperationException($"'{sourceId}' has no output port '{outputPort}'"))),
                SENode se when SENode.TypeForOutputPin(outputPort) == DataType.Boolean =>
                    new DataOutput(DataType.Boolean, Boolean: _superelevation.IsDefined(SENode.PropertyForOutputPin(outputPort)!)),
                SENode se when SENode.TypeForOutputPin(outputPort) == DataType.Number =>
                    new DataOutput(DataType.Number, Number: _superelevation.GetSlope(SENode.PropertyForOutputPin(outputPort)!)),
                SENode => throw new InvalidOperationException($"'{sourceId}' has no output port '{outputPort}'"),
                CantNode when CantNode.TypeForOutputPin(outputPort) == DataType.Boolean =>
                    new DataOutput(DataType.Boolean, Boolean: _cant.IsDefined),
                CantNode when CantNode.TypeForOutputPin(outputPort) == DataType.Number =>
                    new DataOutput(DataType.Number, Number: _cant.GetNumber(CantNode.PropertyForOutputPin(outputPort)!)),
                CantNode => throw new InvalidOperationException($"'{sourceId}' has no output port '{outputPort}'"),
                _ => throw new InvalidOperationException($"'{sourceId}' has no evaluatable data output")
            };
        }
        finally
        {
            _activeDataOutputs.Remove(sourceId);
        }
    }

    private Link FindLink(string id) => _linksById.TryGetValue(id, out var link)
        ? link : throw new KeyNotFoundException($"link '{id}' is not defined yet");

    private Link FindAuxiliaryProducerLink(string id) =>
        _auxiliaryLinkCompositeByProducerId.GetValueOrDefault(id) ??
        (_auxiliaryLinkSegmentsByProducerId.TryGetValue(id, out List<Link>? segments) && segments.Count > 0
            ? segments[0]
            : FindLink(id));

    private DataOutput EvalProperty(PropertyNode property, Scope scope)
    {
        string sourceId = property.DataInputs?.GetValueOrDefault("Element")
            ?? throw new InvalidOperationException($"'{property.Id}' has no Element input");

        string? elementPort = property.DataInputPorts?.GetValueOrDefault("Element");
        if (scope.Nodes.TryGetValue(sourceId, out var elementNode) && elementNode is PointNode pointNode &&
            elementPort == PointNode.LinkOutputPin && property.Property == "IsValid")
            return new DataOutput(DataType.Boolean, Boolean: pointNode is AuxiliaryPointNode
                ? _auxiliaryLinkCompositeByProducerId.ContainsKey(pointNode.Id) && !_invalidLinkIds.Contains(pointNode.Id)
                : !_invalidLinkIds.Contains(pointNode.LinkId ?? pointNode.Id) && _linksById.ContainsKey(pointNode.LinkId ?? pointNode.Id));

        if (scope.Nodes.TryGetValue(sourceId, out elementNode) && elementNode is PointNode && elementPort != PointNode.LinkOutputPin)
        {
            if (property.Property == "IsValid")
                return new DataOutput(DataType.Boolean, Boolean: scope.Points.TryGetValue(sourceId, out Point? scopedPoint) && scopedPoint.IsValid);
            if (property.Property == "Id")
                return new DataOutput(DataType.String, Text: sourceId);
        }
        if (scope.Nodes.TryGetValue(sourceId, out elementNode) && elementNode is AuxiliaryLinkNode && property.Property == "IsValid")
            return new DataOutput(DataType.Boolean, Boolean: !_invalidLinkIds.Contains(sourceId) &&
                (_auxiliaryLinkCompositeByProducerId.ContainsKey(sourceId) || _auxiliaryCurveSegments.ContainsKey(sourceId)));
        if (scope.Nodes.TryGetValue(sourceId, out elementNode) && elementNode is LinkNode && property.Property == "IsValid")
            return new DataOutput(DataType.Boolean, Boolean: !_invalidLinkIds.Contains(sourceId) && _linksById.ContainsKey(sourceId));

        DataOutput source = EvalDataOutput(sourceId, scope, elementPort);
        if (source.Type != DataType.Element)
            throw new InvalidOperationException($"'{sourceId}' does not provide an element");

        if (source.Point is { } point)
            return property.Property switch
            {
                "X" => new DataOutput(DataType.Number, Number: point.X),
                "Y" => new DataOutput(DataType.Number, Number: point.Y),
                "Offset" => new DataOutput(DataType.Number, Number: point.X),
                "Elevation" => new DataOutput(DataType.Number, Number: point.Y),
                "Code" => new DataOutput(DataType.String, Text: point.Code ?? ""),
                "HasCode" => new DataOutput(DataType.Boolean, Boolean: !string.IsNullOrEmpty(point.Code)),
                "DistanceTo" => new DataOutput(DataType.Number, Number: DistanceTo(property, point, scope)),
                "SlopeTo" => new DataOutput(DataType.Number, Number: SlopeTo(property, point, scope)),
                _ => throw new InvalidOperationException($"unknown Point property '{property.Property}'")
            };

        if (source.Link is { } link)
            return EvalLinkProperty(property, link, scope);

        throw new InvalidOperationException($"'{sourceId}' did not produce an element value");
    }

    private double DistanceTo(PropertyNode property, Point point, Scope scope)
    {
        Point other = GetOtherPoint(property, scope);
        return Math.Sqrt(Math.Pow(other.X - point.X, 2) + Math.Pow(other.Y - point.Y, 2));
    }

    private double SlopeTo(PropertyNode property, Point point, Scope scope)
    {
        Point other = GetOtherPoint(property, scope);
        return (other.Y - point.Y) / (other.X - point.X);
    }

    private Point GetOtherPoint(PropertyNode property, Scope scope)
    {
        string otherId = property.DataInputs?.GetValueOrDefault("OtherPoint")
            ?? throw new InvalidOperationException($"'{property.Id}' has no OtherPoint input");

        DataOutput other = EvalDataOutput(otherId, scope, property.DataInputPorts?.GetValueOrDefault("OtherPoint"));
        return other.Point ?? throw new InvalidOperationException($"'{otherId}' is not a Point");
    }

    private DataOutput EvalLinkProperty(PropertyNode property, Link link, Scope scope)
    {
        List<Point> path = LinkPathPoints(link, scope);
        Point start = path[0];
        Point end = path[^1];
        double xLength = end.X - start.X;
        double yLength = end.Y - start.Y;
        double length = Enumerable.Range(0, path.Count - 1)
            .Sum(index => Math.Sqrt(Math.Pow(path[index + 1].X - path[index].X, 2) + Math.Pow(path[index + 1].Y - path[index].Y, 2)));
        double regressionSlope = path.Count == 2 ? yLength / xLength : RegressionSlope(path);
        double regressionIntercept = path.Count == 2 ? start.Y - regressionSlope * start.X : RegressionIntercept(path);
        return property.Property switch
        {
            "Start" => new DataOutput(DataType.String, Text: link.Start),
            "End" => new DataOutput(DataType.String, Text: link.End),
            "Code" => new DataOutput(DataType.String, Text: link.Code),
            "HasCode" => new DataOutput(DataType.Boolean, Boolean: !string.IsNullOrEmpty(link.Code)),
            "Slope" => new DataOutput(DataType.Number, Number: yLength / xLength),
            "Length" => new DataOutput(DataType.Number, Number: length),
            "XLength" => new DataOutput(DataType.Number, Number: xLength),
            "YLength" => new DataOutput(DataType.Number, Number: yLength),
            "StartPoint" => new DataOutput(DataType.Element, Point: start),
            "EndPoint" => new DataOutput(DataType.Element, Point: end),
            "MaxY" => new DataOutput(DataType.Number, Number: path.Max(point => point.Y)),
            "MinY" => new DataOutput(DataType.Number, Number: path.Min(point => point.Y)),
            "LinearRegressionSlope" => new DataOutput(DataType.Number, Number: regressionSlope),
            "LinearRegressionInterceptY" => new DataOutput(DataType.Number, Number: regressionIntercept),
            "MaxInterceptY" => new DataOutput(DataType.Number, Number: InterceptY(property, path, scope, maximum: true)),
            "MinInterceptY" => new DataOutput(DataType.Number, Number: InterceptY(property, path, scope, maximum: false)),
            "HasIntersection" => new DataOutput(DataType.Boolean, Boolean: HasIntersection(property, path, scope)),
            _ => throw new InvalidOperationException($"unknown Link property '{property.Property}'")
        };
    }

    private List<Point> LinkPathPoints(Link link, Scope scope)
    {
        var points = new List<Point> { FindLinkEndpoint(link.Start, scope) };
        if (link.PathPoints is { Count: > 0 }) points.AddRange(link.PathPoints);
        points.Add(FindLinkEndpoint(link.End, scope));
        return points;
    }

    private static double RegressionSlope(IReadOnlyList<Point> points)
    {
        double meanX = points.Average(point => point.X);
        double meanY = points.Average(point => point.Y);
        double variance = points.Sum(point => Math.Pow(point.X - meanX, 2));
        return points.Sum(point => (point.X - meanX) * (point.Y - meanY)) / variance;
    }

    private static double RegressionIntercept(IReadOnlyList<Point> points)
    {
        double slope = RegressionSlope(points);
        return points.Average(point => point.Y) - slope * points.Average(point => point.X);
    }

    private double InterceptY(PropertyNode property, IReadOnlyList<Point> points, Scope scope, bool maximum)
    {
        double slope = EvalNumberInput(property, "Slope", property.Slope, scope, isSlope: true);
        return maximum
            ? points.Max(point => point.Y - slope * point.X)
            : points.Min(point => point.Y - slope * point.X);
    }

    private bool HasIntersection(PropertyNode property, IReadOnlyList<Point> path, Scope scope)
    {
        string otherId = property.DataInputs?.GetValueOrDefault("OtherLink")
            ?? throw new InvalidOperationException($"'{property.Id}' has no OtherLink input");
        DataOutput otherOutput = EvalDataOutput(otherId, scope, property.DataInputPorts?.GetValueOrDefault("OtherLink"));
        Link other = otherOutput.Link ?? throw new InvalidOperationException($"'{otherId}' is not a Link");
        List<Point> otherPath = LinkPathPoints(other, scope);
        for (int i = 0; i < path.Count - 1; i++)
        for (int j = 0; j < otherPath.Count - 1; j++)
            if (SegmentsIntersect(path[i], path[i + 1], otherPath[j], otherPath[j + 1], property.ExtendLink1, property.ExtendLink2))
                return true;
        return false;
    }

    private static bool SegmentsIntersect(Point a, Point b, Point c, Point d, bool extendFirst, bool extendSecond)
    {
        const double epsilon = 1e-10;
        double rx = b.X - a.X, ry = b.Y - a.Y;
        double sx = d.X - c.X, sy = d.Y - c.Y;
        double denominator = Cross(rx, ry, sx, sy);
        double qpx = c.X - a.X, qpy = c.Y - a.Y;

        if (Math.Abs(denominator) > epsilon)
        {
            double t = Cross(qpx, qpy, sx, sy) / denominator;
            double u = Cross(qpx, qpy, rx, ry) / denominator;
            return (extendFirst || t >= -epsilon && t <= 1 + epsilon)
                && (extendSecond || u >= -epsilon && u <= 1 + epsilon);
        }

        if (Math.Abs(Cross(qpx, qpy, rx, ry)) > epsilon) return false;
        double lengthSquared = rx * rx + ry * ry;
        if (lengthSquared <= epsilon)
        {
            double otherLengthSquared = sx * sx + sy * sy;
            if (otherLengthSquared <= epsilon)
                return Math.Abs(a.X - c.X) <= epsilon && Math.Abs(a.Y - c.Y) <= epsilon;
            double u = ((a.X - c.X) * sx + (a.Y - c.Y) * sy) / otherLengthSquared;
            return extendSecond || u >= -epsilon && u <= 1 + epsilon;
        }

        double t0 = (qpx * rx + qpy * ry) / lengthSquared;
        if (sx * sx + sy * sy <= epsilon)
            return extendFirst || t0 >= -epsilon && t0 <= 1 + epsilon;
        double t1 = t0 + (sx * rx + sy * ry) / lengthSquared;
        double otherMin = Math.Min(t0, t1), otherMax = Math.Max(t0, t1);
        double firstMin = extendFirst ? double.NegativeInfinity : 0;
        double firstMax = extendFirst ? double.PositiveInfinity : 1;
        double overlapMin = extendSecond ? double.NegativeInfinity : otherMin;
        double overlapMax = extendSecond ? double.PositiveInfinity : otherMax;
        return Math.Max(firstMin, overlapMin) <= Math.Min(firstMax, overlapMax) + epsilon;
    }

    private static double Cross(double ax, double ay, double bx, double by) => ax * by - ay * bx;

    private Point FindLinkEndpoint(string name, Scope scope)
    {
        if (string.IsNullOrEmpty(name) || string.Equals(name, "Origin", StringComparison.OrdinalIgnoreCase))
            return scope.Origin;
        return scope.Points.Values.FirstOrDefault(point => string.Equals(point.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? (scope.Points.TryGetValue(name, out Point? point) ? point : null)
            ?? _intersectionHelperPoints.GetValueOrDefault(name)
            ?? throw new KeyNotFoundException($"point '{name}' is not defined yet");
    }

    private double EvalMathOutput(MathNode node, Scope scope)
    {
        double a = EvalNumberInput(node, "A", node.A, scope);
        double b = EvalNumberInput(node, "B", node.B, scope);
        return node.Operation switch
        {
            "Add" => a + b,
            "Subtract" => a - b,
            "Multiply" => a * b,
            "Divide" => a / b,
            "Modulo" => a % b,
            "Min" => Math.Min(a, b),
            "Max" => Math.Max(a, b),
            _ => throw new InvalidOperationException($"unknown Math operation '{node.Operation}'")
        };
    }

    private bool EvalLogicOutput(LogicNode node, Scope scope)
    {
        if (node.Operation is "And" or "Or" or "Not")
        {
            bool a = EvalBooleanInput(node, "A", node.A, scope);
            bool b = node.Operation != "Not" && EvalBooleanInput(node, "B", node.B, scope);
            return node.Operation switch
            {
                "And" => a && b,
                "Or" => a || b,
                "Not" => !a,
                _ => throw new InvalidOperationException($"unknown Logic operation '{node.Operation}'")
            };
        }

        double left = EvalNumberInput(node, "A", node.A, scope);
        double right = EvalNumberInput(node, "B", node.B, scope);
        return node.Operation switch
        {
            "Greater" => left > right,
            "GreaterOrEqual" => left >= right,
            "Equal" => left == right,
            "NotEqual" => left != right,
            "LessOrEqual" => left <= right,
            "Less" => left < right,
            _ => throw new InvalidOperationException($"unknown Logic operation '{node.Operation}'")
        };
    }

    private double EvalNumberInput(Node node, string input, string fallback, Scope scope, bool isSlope = false)
    {
        if (node.DataInputs?.TryGetValue(input, out string? sourceId) == true)
        {
            DataOutput value = EvalDataOutput(sourceId, scope, node.DataInputPorts?.GetValueOrDefault(input));
            if (value.Type != DataType.Number)
                throw new GraphException(node.Id, $"{input} input source '{sourceId}' is not numeric");
            return value.Number;
        }
        return isSlope ? EvalSlope(fallback, scope) : Eval(fallback, scope);
    }

    private bool EvalBooleanInput(Node node, string input, string fallback, Scope scope)
    {
        if (node.DataInputs?.TryGetValue(input, out string? sourceId) == true)
        {
            DataOutput value = EvalDataOutput(sourceId, scope, node.DataInputPorts?.GetValueOrDefault(input));
            if (value.Type != DataType.Boolean)
                throw new GraphException(node.Id, $"{input} input '{sourceId}' is not Boolean");
            return value.Boolean;
        }
        return Eval(fallback, scope) != 0;
    }

    private bool EvalBranchCondition(BranchNode node, Scope scope)
    {
        if (node.DataInputs?.TryGetValue("Condition", out string? sourceId) == true)
        {
            DataOutput value = EvalDataOutput(sourceId, scope, node.DataInputPorts?.GetValueOrDefault("Condition"));
            if (value.Type != DataType.Boolean)
                throw new GraphException(node.Id, $"Condition input '{sourceId}' is not Boolean");
            return value.Boolean;
        }
        return Eval(node.Condition, scope) != 0;
    }

    private void AddLinkNode(LinkNode link, Scope scope, bool isAuxiliary)
    {
        try
        {
            string startId = PointReference(link, "Start", link.Start, scope) ?? "";
            string endId = PointReference(link, "End", link.End, scope) ?? "";
            string startName = LinkPoint(string.IsNullOrWhiteSpace(startId) ? "Origin" : startId, scope);
            string endName = LinkPoint(endId, scope);
            if (string.IsNullOrEmpty(startName)) throw new GraphException(link.Id, "start point is required");
            if (string.IsNullOrEmpty(endName)) throw new GraphException(link.Id, "end point is required");
            Point start = Find(startName, scope);
            Point end = Find(endName, scope);
            if (!start.IsValid || !end.IsValid)
                throw new GraphException(link.Id, !start.IsValid
                    ? $"start point '{start.Name}' is invalid"
                    : $"end point '{end.Name}' is invalid");

            var output = new Link(startName, endName, isAuxiliary ? "" : Text(link.Code));
            if (isAuxiliary)
                AddGeneratedAuxiliaryLinks(link.Id, [output]);
            else
                AddLink(link.Id, output, link.Id, isAuxiliary: false);
        }
        catch (GraphException ex)
        {
            string message = ex.Message.Contains(": ", StringComparison.Ordinal)
                ? ex.Message[(ex.Message.IndexOf(": ", StringComparison.Ordinal) + 2)..]
                : ex.Message;
            _invalidLinkIds.Add(link.Id);
            _result.ExecutionIssues.Add(new ExecutionIssue(link.Id, message));
        }
        catch (KeyNotFoundException ex)
        {
            _invalidLinkIds.Add(link.Id);
            _result.ExecutionIssues.Add(new ExecutionIssue(link.Id, ex.Message));
        }
    }

    private void AddLink(string id, Link link, string? legacyId = null, bool isAuxiliary = false)
    {
        if (isAuxiliary)
        {
            _result.AuxiliaryLinks.Add(link);
            _result.AuxiliaryLinkIds.Add(id);
        }
        else
        {
            _result.Links.Add(link);
            _result.LinkIds.Add(id);
        }
        if (isAuxiliary)
        {
            _auxiliaryLinkIds.Add(id);
            if (legacyId != null) _auxiliaryLinkIds.Add(legacyId);
        }
        _linksById[id] = link;
        if (legacyId != null) _linksById[legacyId] = link;
    }

    private void Call(CallNode call, Scope scope, int depth)
    {
        if (!_graph.Functions.TryGetValue(call.Function, out var function))
            throw new GraphException(call.Id, $"function '{call.Function}' not found");

        string? at = PointReference(call, "At", call.At, scope);
        Point origin = at == null ? scope.Origin : Find(at, scope);
        var inner = new Scope(Index(function.Nodes), origin);
        foreach (var p in function.Parameters)
            inner.Variables[p.Name] = call.Args.TryGetValue(p.Name, out var text) ? Eval(text, scope) : p.Default;

        var unknown = call.Args.Keys.Except(function.Parameters.Select(p => p.Name)).FirstOrDefault();
        if (unknown != null) throw new GraphException(call.Id, $"unknown argument '{unknown}'");

        Chain(function.Entry, inner, depth + 1);
        foreach (var (id, point) in inner.Points) scope.Points[$"{call.Id}.{id}"] = point;
    }

    private static Point Find(string id, Scope scope) =>
        string.Equals(id, "Origin", StringComparison.OrdinalIgnoreCase) ? scope.Origin
            : scope.Points.TryGetValue(id, out var point) ? point
            : throw new KeyNotFoundException($"point '{id}' is not defined yet");

    private string? PointReference(Node node, string input, string? fallback, Scope scope)
    {
        if (node.DataInputs?.TryGetValue(input, out string? sourceId) != true || sourceId == null) return fallback;
        DataOutput output = EvalDataOutput(sourceId, scope, node.DataInputPorts?.GetValueOrDefault(input));
        return output.Point?.Name ?? throw new GraphException(node.Id, $"'{input}' input '{sourceId}' is not a Point");
    }

    private string? LinkReference(Node node, string input, string? fallback, Scope scope)
    {
        if (node.DataInputs?.TryGetValue(input, out string? sourceId) != true || sourceId == null) return fallback;
        DataOutput output = EvalDataOutput(sourceId, scope, node.DataInputPorts?.GetValueOrDefault(input));
        return output.Link != null ? sourceId : throw new GraphException(node.Id, $"'{input}' input '{sourceId}' is not a Link");
    }

    private static string LinkPoint(string id, Scope scope) =>
        string.IsNullOrEmpty(id) || string.Equals(id, "Origin", StringComparison.OrdinalIgnoreCase)
            ? "Origin"
            : Find(id, scope).Name;

    private double Eval(string text, Scope scope)
    {
        if (!_compiled.TryGetValue(text, out var expression))
            _compiled[text] = expression = Expression.Compile(text);
        return expression(name => Resolve(name, scope));
    }

    private double EvalSlope(string text, Scope scope)
    {
        if (!_compiled.TryGetValue(text, out var expression))
            _compiled[text] = expression = Expression.Compile(text);
        return expression(name =>
        {
            double value = Resolve(name, scope);
            if (!scope.SlopeParameters.Contains(name)) return value;
            if (value == 0) throw new InvalidOperationException($"Slope parameter '{name}' cannot be 0:1 when used as a slope.");
            double grade = 1 / value;
            if (!double.IsFinite(grade)) throw new InvalidOperationException($"Slope parameter '{name}' is too close to 0:1 to use as a finite slope.");
            return grade;
        });
    }

    private double Resolve(string name, Scope scope)
    {
        if (scope.Variables.TryGetValue(name, out double value)) return value;
        if (_constants.TryGetValue(name, out value)) return value;

        int dot = name.LastIndexOf('.');
        if (dot > 0)
        {
            string owner = name[..dot], member = name[(dot + 1)..];
            if (_graph.Targets.Contains(owner))
            {
                _targets.TryGetValue(owner, out var target);
                return member switch
                {
                    "IsValid" => target != null ? 1 : 0,
                    "Offset" => target?.Offset ?? throw new InvalidOperationException($"'{owner}' has no offset"),
                    "Elevation" => target?.Elevation ?? throw new InvalidOperationException($"'{owner}' has no elevation"),
                    _ => throw new KeyNotFoundException($"unknown member '{name}'")
                };
            }
            if (scope.Points.TryGetValue(owner, out var point))
            {
                if (member == "X") return point.X;
                if (member == "Y") return point.Y;
            }
        }
        throw new KeyNotFoundException($"unknown name '{name}'");
    }
}