using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SEdit.Core;

public sealed class PktNotSupportedException(IReadOnlyList<string> issues)
    : Exception("PKT export does not support yet: " + string.Join("; ", issues))
{
    public IReadOnlyList<string> Issues { get; } = issues;
}

/// <summary>
/// Writes a Subassembly Composer .pkt (a ZIP of ATC, XAML and metadata files).
/// Only what real SAC files and the Composer assemblies have confirmed is written; anything else is refused, never guessed.
/// Written: Point, Link, Shape, Output, Branch, auxiliary geometry, and advanced geometry nodes; In parameters (Double, Integer, Grade, String, Enum),
/// Out parameters, point/link/shape codes (literal or a String parameter), offset/elevation/surface targets,
/// and confirmed point positioning modes.
/// Not written: auxiliary mark points, curve point codes (not exposed by SAC's CreateCurve activity), control-flow loops, unconnected variable nodes,
/// functions, superelevation, and unverified Layout Mode branching.
/// </summary>
public static partial class PktWriter
{
    public sealed record Ids(Guid Category, Guid Tool, string Base);

    private const string Nl = "\r\n";

    public static byte[] Write(Graph graph, string toolName) => Write(graph, toolName, StableIds(toolName));

    public static byte[] Write(Graph graph, string toolName, Ids ids)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in Files(graph, toolName, ids))
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var output = entry.Open();
                output.Write(bytes);
            }
        return stream.ToArray();
    }

    private static readonly string[] Reserved = { "Geometry", "SubassemblyErrorCenter", "SubassemblyRunMode" };

    // Enum constants every SAC subassembly defines (name, key). Items of custom Enum parameters are added to these.
    private static readonly (string Name, int Key)[] BuiltInConstants =
    {
        ("AwayFromCrown", 41), ("Left", 1), ("LeftInsideLane", 20), ("LeftInsideShoulder", 21), ("LeftOutsideLane", 22),
        ("LeftOutsideShoulder", 23), ("No", 11), ("None", -1), ("Right", 0), ("RightInsideLane", 24),
        ("RightInsideShoulder", 25), ("RightOutsideLane", 26), ("RightOutsideShoulder", 27), ("Supported", 30),
        ("TowardsCrown", 40), ("Unsupported", 31), ("Yes", 10)
    };

    private enum Kind { Point, GetMarkPoint, Link, Intersection, SurfaceLink, Curve, DaylightRounding, FilletArc, OffsetGeometry, LoopGeometry, Shape, Output, Branch }

    private sealed record Act(Kind Kind, Node Node, string Name, string[] Args, string? Extra);

    private sealed record FlowEdges(string? Next, string? Then, string? Else);

    private sealed record TargetSpec(string Name, string DisplayName, TargetParameterType Type, bool IsEnabled,
        double Value, IReadOnlyList<SurfaceVertex>? SurfaceVertices);

    private sealed record Plan(List<Parameter> Parameters, List<Act> Acts, Parameter? Side,
        //string Entry, IReadOnlyDictionary<string, FlowEdges> Edges);
        string Entry, IReadOnlyDictionary<string, FlowEdges> Edges, List<TargetSpec> Targets);

    /// <summary>The files in the order SAC writes them.</summary>
    public static List<(string Name, byte[] Bytes)> Files(Graph graph, string toolName, Ids ids)
    {
        var issues = new List<string>();
        var plan = Build(graph, toolName, issues);
        if (plan == null || issues.Count > 0) throw new PktNotSupportedException(issues);

        string atc = Template("atc.xml")
            .Replace("{{CategoryId}}", ids.Category.ToString("D"))
            .Replace("{{ToolId}}", ids.Tool.ToString("D"))
            .Replace("{{ToolName}}", SecurityElement.Escape(toolName))
            .Replace("{{Base}}", ids.Base)
            .Replace("          <Params />", AtcParams(plan));

        string emd = Template("emd.xml").Replace("    <Groups />", EmdGroups(plan));

        string xaml = Xaml(plan);
        foreach (var (what, text) in new[] { ("atc", atc), ("xaml", xaml), ("emd", emd) })
            if (text.Contains("{{")) throw new InvalidOperationException($"unfilled template placeholder in the {what} part: the template file in the project was edited or is out of date");

        return new()
        {
            ($"{ids.Base}.atc", Bytes(atc)),
            ("[Content_Types].xml", Bytes(Template("content_types.xml"))),
            ($"{ids.Base}.cfg", Bytes(Template("cfg.xml"))),
            ($"{ids.Base}.xaml", Bytes(xaml)),
            ($"{ids.Base}.pvd", Bytes(Template("pvd.xml"))),
            ($"{ids.Base}.emd", Bytes(emd)),
            ($"{ids.Base}.cdmd", Bytes(Template("cdmd.xml")))
        };
    }

    /// <summary>Same tool name gives the same IDs, so an updated file stays the same subassembly.</summary>
    public static Ids StableIds(string toolName)
    {
        Guid Derive(string key) => new(MD5.HashData(Encoding.UTF8.GetBytes(key)));
        return new Ids(Derive("category:" + toolName), Derive("tool:" + toolName), Derive("file:" + toolName).ToString("N"));
    }

    public static List<string> Check(Graph graph, string toolName)
    {
        var issues = new List<string>();
        Build(graph, toolName, issues);
        return issues;
    }

    // ---- targets (markup copied from a SAC file: SimpleLink.pkt) ----

    private const double PreviewOffset = 5, PreviewElevation = -0.5;

    private static bool IsSet(string? target) => !string.IsNullOrWhiteSpace(target) && !string.Equals(target, "None", StringComparison.OrdinalIgnoreCase);

    private static List<TargetSpec> CheckTargets(Graph graph, List<string> issues)
    {
        var result = new List<TargetSpec>();
        var points = graph.Nodes.OfType<PointNode>().ToList();
        var surfaceLinks = graph.Nodes.Select(node => node switch
        {
            SurfaceLinkNode link => (Id: (string?)link.Id, SurfaceTarget: (string?)link.SurfaceTarget, link.StartOffsetTarget, link.EndOffsetTarget),
            AuxiliarySurfaceLinkNode link => (Id: (string?)link.Id, SurfaceTarget: (string?)link.SurfaceTarget, link.StartOffsetTarget, link.EndOffsetTarget),
            DaylightRoundingNode link => (Id: (string?)link.Id, SurfaceTarget: (string?)link.SurfaceTarget, StartOffsetTarget: (string?)null, EndOffsetTarget: (string?)null),
            LoopGeometryNode loop => (Id: (string?)loop.Id, SurfaceTarget: loop.SurfaceTarget, StartOffsetTarget: (string?)null, EndOffsetTarget: (string?)null),
            _ => (Id: (string?)null, SurfaceTarget: (string?)null, StartOffsetTarget: (string?)null, EndOffsetTarget: (string?)null)
        }).Where(link => link.Id != null).ToList();
        foreach (var duplicate in graph.TargetParameters.GroupBy(target => target.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            issues.Add($"duplicate target '{duplicate.Key}'");
        foreach (var target in graph.TargetParameters)
        {
            foreach (string problem in GraphEditor.CheckTargetParameter(target))
                issues.Add($"target '{target.Name}': {problem}");
            if (!PlainNumber(Math.Round(target.Value, 3))) issues.Add($"target '{target.Name}': value format");
            if (graph.Parameters.Any(p => string.Equals(p.Name, target.Name, StringComparison.OrdinalIgnoreCase)))
                issues.Add($"target '{target.Name}' has the name of a parameter");
            if (!graph.Targets.Contains(target.Name, StringComparer.OrdinalIgnoreCase))
                issues.Add($"target '{target.Name}' is not listed as a target");
        }

        var names = graph.Targets.Concat(graph.TargetParameters.Select(target => target.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string name in names)
        {
            if (!SafeName().IsMatch(name)) { issues.Add($"target name '{name}'"); continue; }
            if (graph.Parameters.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                issues.Add($"target '{name}' has the name of a parameter");
            var definition = graph.TargetParameters.FirstOrDefault(target => string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase));
            bool usedAsOffset = points.Any(p => string.Equals(p.OffsetTarget, name, StringComparison.OrdinalIgnoreCase)) ||
                surfaceLinks.Any(link => string.Equals(link.StartOffsetTarget, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(link.EndOffsetTarget, name, StringComparison.OrdinalIgnoreCase));
            bool usedAsElevation = points.Any(p => string.Equals(p.ElevationTarget, name, StringComparison.OrdinalIgnoreCase));
            bool usedAsSurface = points.Any(p => string.Equals(p.SurfaceTarget, name, StringComparison.OrdinalIgnoreCase)) ||
                surfaceLinks.Any(link => string.Equals(link.SurfaceTarget, name, StringComparison.OrdinalIgnoreCase));
            if (usedAsOffset && usedAsElevation)
                issues.Add($"target '{name}' is used as offset and as elevation target");
            else if (usedAsSurface && (usedAsOffset || usedAsElevation))
                issues.Add($"target '{name}' is used by incompatible point target fields");
            else if (!usedAsOffset && !usedAsElevation && !usedAsSurface) issues.Add($"target '{name}' is not used by any point or surface link");
            else if (definition != null &&
                     (definition.Type == TargetParameterType.Offset && (!usedAsOffset || usedAsElevation || usedAsSurface) ||
                      definition.Type == TargetParameterType.Elevation && (!usedAsElevation || usedAsOffset || usedAsSurface) ||
                      definition.Type == TargetParameterType.Surface && !usedAsSurface))
                issues.Add($"target '{name}' is assigned to a geometry field that does not match its type");
            else
            {
                var type = definition?.Type ?? (usedAsOffset ? TargetParameterType.Offset : usedAsElevation ? TargetParameterType.Elevation : TargetParameterType.Surface);
                result.Add(new TargetSpec(name, definition?.DisplayName is { } displayName && !string.IsNullOrWhiteSpace(displayName)
                        ? displayName.Trim() : name,
                    type, definition?.IsEnabled ?? true,
                    definition == null ? type switch
                    {
                        TargetParameterType.Offset => PreviewOffset,
                        TargetParameterType.Elevation => PreviewElevation,
                        _ => 0
                    } : Math.Round(definition.Value, 3),
                    definition?.SurfaceVertices));
            }
        }
        foreach (var p in points)
        {
            foreach (var (field, value, expectedType) in new[]
                     {
                         ("OffsetTarget", p.OffsetTarget, TargetParameterType.Offset),
                         ("ElevationTarget", p.ElevationTarget, TargetParameterType.Elevation),
                         ("SurfaceTarget", p.SurfaceTarget, TargetParameterType.Surface)
                     })
            {
                if (!IsSet(value)) continue;
                if (!names.Contains(value!, StringComparer.OrdinalIgnoreCase)) issues.Add($"'{p.Id}' {field} '{value}' is not a target");
                var definition = graph.TargetParameters.FirstOrDefault(target => string.Equals(target.Name, value, StringComparison.OrdinalIgnoreCase));
                if (definition != null && definition.Type != expectedType)
                    issues.Add($"'{p.Id}' {field} '{value}' has type {definition.Type}, expected {expectedType}");
                string geometry = p.GeometryType == "Delta X and Delta Y" && p.Slope != null ? "Slope and Delta X" : p.GeometryType;
                if (expectedType == TargetParameterType.Surface && geometry is not ("Delta X on Surface" or "Slope to Surface"))
                    issues.Add($"'{p.Id}' {field} with '{geometry}' (surface targets require Delta X on Surface or Slope to Surface)");
                else if (expectedType != TargetParameterType.Surface && geometry != "Slope and Delta X")
                    issues.Add($"'{p.Id}' {field} with '{geometry}' (only Slope and Delta X is confirmed by a SAC sample)");
            }
        }
        foreach (var link in surfaceLinks)
        {
            foreach (var (field, value, expectedType) in new[]
                     {
                         ("SurfaceTarget", (string?)link.SurfaceTarget, TargetParameterType.Surface),
                         ("StartOffsetTarget", link.StartOffsetTarget, TargetParameterType.Offset),
                         ("EndOffsetTarget", link.EndOffsetTarget, TargetParameterType.Offset)
                     })
            {
                if (!IsSet(value)) continue;
                if (!names.Contains(value!, StringComparer.OrdinalIgnoreCase)) issues.Add($"'{link.Id}' {field} '{value}' is not a target");
                var definition = graph.TargetParameters.FirstOrDefault(target => string.Equals(target.Name, value, StringComparison.OrdinalIgnoreCase));
                if (definition != null && definition.Type != expectedType)
                    issues.Add($"'{link.Id}' {field} '{value}' has type {definition.Type}, expected {expectedType}");
            }
        }
        return result;
    }

    // ---- checking and planning ----

    private static Plan? Build(Graph graph, string toolName, List<string> issues)
    {
        graph = GraphEditor.EnsureGeneratedPointIds(GraphJson.MigrateGeneratedLinkIds(GraphEditor.EnsureSideParameter(graph)));
        graph = GraphEditor.Flatten(graph); // groups are inlined: SAC's nested flowchart markup is not verified
        if (!SafeName().IsMatch(toolName)) issues.Add($"tool name '{toolName}' (use letters, digits, underscore; must not start with a digit)");
        //if (graph.Targets.Count > 0) issues.Add("targets (not written yet)");
        var targetKinds = CheckTargets(graph, issues);
        if (graph.Functions.Count > 0) issues.Add("functions (need a SAC sample)");

        // parameters
        Parameter? side = null;
        var parameters = new List<Parameter>();
        foreach (var p in graph.Parameters)
        {
            foreach (string problem in GraphEditor.CheckParameter(p)) issues.Add($"parameter '{p.Name}': {problem}");
            if (!SafeName().IsMatch(p.Name)) issues.Add($"parameter name '{p.Name}'");
            if (Reserved.Contains(p.Name)) issues.Add($"parameter name '{p.Name}' is reserved");
            if (p.Name == "Side")
            {
                if (p.Type != ParamType.Enum || p.Direction != ParamDirection.In ||
                    p.Choices == null || !p.Choices.SequenceEqual(Parameter.CreateSide().Choices!) ||
                    p.Default is not (-1 or 0 or 1))
                    issues.Add("parameter 'Side' must be an In Side value (None = -1, Right = 0, Left = 1)");
                side = p;
                continue;
            }
            parameters.Add(p);
            if (p.Choices != null)
                foreach (var c in p.Choices)
                {
                    var builtIn = BuiltInConstants.FirstOrDefault(b => b.Name == c.Name);
                    if (builtIn.Name != null && builtIn.Key != c.Value)
                        issues.Add($"parameter '{p.Name}': choice '{c.Name}' has another value in SAC ({builtIn.Key})");
                }
            foreach (var d in new[] { p.Default, }) if (!PlainNumber(d)) issues.Add($"parameter '{p.Name}': default {d} (number format)");
        }
        foreach (var dup in graph.Parameters.GroupBy(p => p.Name).Where(g => g.Count() > 1)) issues.Add($"duplicate parameter '{dup.Key}'");

        // nodes
        var acts = new List<Act>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var points = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Origin" };
        var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var loopOutputLinkIds = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var offsetOutputLinkIds = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var auxiliaryLinkNames = GraphEditor.AuxiliaryLinkOutputs(graph)
            .ToDictionary(output => output.ProducerId, output => output.Id, StringComparer.OrdinalIgnoreCase);
        bool hasConnectedData = graph.Nodes.Any(node => node.DataInputs is { Count: > 0 } || node.DataInputConnections is { Count: > 0 }) ||
            graph.Nodes.OfType<PointNode>().Any(point => point.ValueInputs is { Count: > 0 }) ||
            graph.Nodes.OfType<BranchNode>().Any();
        var setValuesByNode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var setValuesByVariable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byId = graph.Nodes.GroupBy(n => n.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        string? id = string.IsNullOrEmpty(graph.Entry) ? null : graph.Entry;
        if (id == null) issues.Add("empty graph");
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var continuationByNode = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var edges = new Dictionary<string, FlowEdges>(StringComparer.OrdinalIgnoreCase);

        string? ExecutableTarget(string? target, string? fallback)
        {
            target ??= fallback;
            var skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (target != null && byId.TryGetValue(target, out Node? skippedNode) && skippedNode is SetNode)
            {
                if (!skipped.Add(target))
                {
                    issues.Add($"cycle at '{target}'");
                    return null;
                }
                target = skippedNode.Next ?? fallback;
            }
            return target;
        }

        string? ResolvePoint(Node consumer, string field, string? fallback)
        {
            string? reference = GeometryReference(graph, consumer, field, fallback, expectPoint: true,
                nodes: byId, earlierPoints: points, earlierLinks: links, issues: issues);
            if (reference != null && !points.Contains(reference))
                issues.Add($"'{consumer.Id}' {field} '{reference}' is not an earlier point");
            return reference;
        }

        string[] ResolveLinkList(Node consumer, string field, string fallback)
        {
            var selected = fallback.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(link => ResolveLink(consumer,
                    GraphEditor.IsMultiLinkInput(consumer, field) ? $"{field}#manual" : field, link) ?? "")
                .Where(link => link.Length > 0)
                .ToList();
            foreach (var (input, sourceId, outputPort) in GraphEditor.DataInputEdges(consumer)
                         .Where(edge => GraphEditor.IsMultiLinkInput(consumer, edge.Input)))
            {
                if (outputPort == LoopGeometryNode.LinksOutputPin)
                {
                    if (loopOutputLinkIds.TryGetValue(sourceId, out string[]? outputLinkIds) && outputLinkIds.Length > 0)
                        selected.AddRange(outputLinkIds);
                    else
                        issues.Add($"'{consumer.Id}' {field}: Loop Geometry Links output requires a fixed repetition count and no Surface Target for PKT export");
                }
                else if (outputPort == OffsetGeometryNode.LinksOutputPin)
                {
                    if (offsetOutputLinkIds.TryGetValue(sourceId, out string[]? outputLinkIds))
                        selected.AddRange(outputLinkIds);
                    else
                        issues.Add($"'{consumer.Id}' {field}: Offset Geometry Links output is not available before this node");
                }
                else if (ResolveLink(consumer, $"{field}#connection", sourceId, outputPort, resolveFallbackAsConnection: true) is { Length: > 0 } connected)
                    selected.Add(connected);
            }
            string[] selectedIds = selected.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var remaining = selectedIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ordered = GraphEditor.LinksBefore(graph, consumer.Id).Select(choice => choice.Id)
                .Where(remaining.Remove).ToList();
            ordered.AddRange(selectedIds.Where(remaining.Contains));
            return ordered.ToArray();
        }

        string? ResolveLink(Node consumer, string field, string? fallback, string? outputPortOverride = null,
            bool resolveFallbackAsConnection = false)
        {
            string? reference = GeometryReference(graph, consumer, field, fallback, expectPoint: false,
                nodes: byId, earlierPoints: points, earlierLinks: links, issues: issues,
                outputPortOverride: outputPortOverride, resolveFallbackAsConnection: resolveFallbackAsConnection);
            if (reference != null && !links.ContainsKey(reference))
                issues.Add($"'{consumer.Id}' {field} '{reference}' is not an earlier link");
            return reference;
        }

        void AddIntersection(PointNode point, bool isAuxiliary)
        {
            string intersectionType;
            Node exported;
            if (point is AuxiliaryIntersectionNode auxiliary)
            {
                intersectionType = auxiliary.IntersectionType;
                exported = auxiliary.IntersectionType switch
                {
                    "Intersection: Two Links" => auxiliary with
                    {
                        Link1 = ResolveLink(auxiliary, "Link1", auxiliary.Link1),
                        Link2 = ResolveLink(auxiliary, "Link2", auxiliary.Link2)
                    },
                    "Intersection: Link and Point Slope" => auxiliary with
                    {
                        Link = ResolveLink(auxiliary, "Link", auxiliary.Link),
                        Point = ResolvePoint(auxiliary, "Point", auxiliary.Point)
                    },
                    "Intersection: Two Point Slopes" => auxiliary with
                    {
                        Point1 = ResolvePoint(auxiliary, "Point1", auxiliary.Point1),
                        Point2 = ResolvePoint(auxiliary, "Point2", auxiliary.Point2)
                    },
                    _ => auxiliary
                };
            }
            else
            {
                var normal = (IntersectionPointNode)point;
                intersectionType = normal.IntersectionType;
                exported = normal.IntersectionType switch
                {
                    "Intersection: Two Links" => normal with
                    {
                        Link1 = ResolveLink(normal, "Link1", normal.Link1),
                        Link2 = ResolveLink(normal, "Link2", normal.Link2)
                    },
                    "Intersection: Link and Point Slope" => normal with
                    {
                        Link = ResolveLink(normal, "Link", normal.Link),
                        Point = ResolvePoint(normal, "Point", normal.Point)
                    },
                    "Intersection: Two Point Slopes" => normal with
                    {
                        Point1 = ResolvePoint(normal, "Point1", normal.Point1),
                        Point2 = ResolvePoint(normal, "Point2", normal.Point2)
                    },
                    _ => normal
                };
            }

            if (intersectionType is not ("Intersection: Two Links" or "Intersection: Link and Point Slope" or "Intersection: Two Point Slopes"))
                issues.Add($"'{point.Id}' unknown intersection type '{intersectionType}'");
            string[] slopeArguments = point switch
            {
                AuxiliaryIntersectionNode auxiliaryLinkSlope when intersectionType == "Intersection: Link and Point Slope" =>
                    [Arg(graph, auxiliaryLinkSlope.IntersectionSlope, issues, point.Id, "IntersectionSlope", slopeContext: true)],
                AuxiliaryIntersectionNode auxiliaryTwoSlopes when intersectionType == "Intersection: Two Point Slopes" =>
                    [Arg(graph, auxiliaryTwoSlopes.Slope1, issues, point.Id, "Slope1", slopeContext: true), Arg(graph, auxiliaryTwoSlopes.Slope2, issues, point.Id, "Slope2", slopeContext: true)],
                IntersectionPointNode normal when intersectionType == "Intersection: Link and Point Slope" =>
                    [Arg(graph, normal.IntersectionSlope, issues, point.Id, "IntersectionSlope", slopeContext: true)],
                IntersectionPointNode normal when intersectionType == "Intersection: Two Point Slopes" =>
                    [Arg(graph, normal.Slope1, issues, point.Id, "Slope1", slopeContext: true), Arg(graph, normal.Slope2, issues, point.Id, "Slope2", slopeContext: true)],
                _ => Array.Empty<string>()
            };
            string pointName = GraphEditor.PointOutputId(point);
            acts.Add(new Act(Kind.Intersection, exported, pointName, slopeArguments, isAuxiliary ? "AuxIntersection" : null));
            points.Add(point.Id);
            points.Add(pointName);
        }

        void AddSurfaceLink(Node node, bool isAuxiliary)
        {
            string surfaceTarget;
            string startX;
            string endX;
            string depth;
            string depthForLayoutMode;
            string startName;
            string endName;
            if (node is AuxiliarySurfaceLinkNode auxiliary)
            {
                surfaceTarget = auxiliary.SurfaceTarget;
                startX = auxiliary.StartX;
                endX = auxiliary.EndX;
                depth = auxiliary.Depth;
                depthForLayoutMode = auxiliary.DepthForLayoutMode;
                startName = auxiliary.StartPointName;
                endName = auxiliary.EndPointName;
            }
            else
            {
                var normal = (SurfaceLinkNode)node;
                surfaceTarget = normal.SurfaceTarget;
                startX = normal.StartX;
                endX = normal.EndX;
                depth = normal.Depth;
                depthForLayoutMode = normal.DepthForLayoutMode;
                startName = normal.StartPointName;
                endName = normal.EndPointName;
            }
            if (string.IsNullOrWhiteSpace(startName) || string.IsNullOrWhiteSpace(endName))
                issues.Add($"'{node.Id}' surface-link endpoint names are required");
            if (string.Equals(startName, endName, StringComparison.OrdinalIgnoreCase))
                issues.Add($"'{node.Id}' surface-link endpoint names must be different");
            if (!IsSet(surfaceTarget)) issues.Add($"'{node.Id}' SurfaceTarget is required");

            string[] args =
            [
                Arg(graph, startX, issues, node.Id, "StartX"),
                Arg(graph, endX, issues, node.Id, "EndX"),
                Arg(graph, depth, issues, node.Id, "Depth"),
                Arg(graph, depthForLayoutMode, issues, node.Id, "DepthForLayoutMode")
            ];
            string name = isAuxiliary ? auxiliaryLinkNames.GetValueOrDefault(node.Id) ?? "" : ((SurfaceLinkNode)node).LinkId ?? node.Id;
            if (name.Length == 0) issues.Add($"'{node.Id}' auxiliary link id was not allocated");
            else
            {
                links[node.Id] = name;
                links[name] = name;
            }
            acts.Add(new Act(Kind.SurfaceLink, node, name, args, isAuxiliary ? "Aux" : null));
            if (!string.IsNullOrWhiteSpace(startName)) points.Add(startName);
            if (!string.IsNullOrWhiteSpace(endName)) points.Add(endName);
        }

        void AddCurve(Node node, bool isAuxiliary)
        {
            var curve = (LinkNode)node;
            string creationType;
            string startPoint;
            string centerPoint;
            string arcPoint;
            string endPoint;
            string tessellation;
            string midOrdinate;
            string? linkId;
            string? pointCode = null;
            if (node is AuxiliaryCurveNode auxiliary)
            {
                creationType = auxiliary.CreationType;
                startPoint = auxiliary.StartPoint;
                centerPoint = auxiliary.CenterPoint;
                arcPoint = auxiliary.ArcPoint;
                endPoint = auxiliary.EndPoint;
                tessellation = auxiliary.ArcTessellation;
                midOrdinate = auxiliary.MidOrdinate;
                linkId = null;
            }
            else
            {
                var normal = (CurveNode)node;
                creationType = normal.CreationType;
                startPoint = normal.StartPoint;
                centerPoint = normal.CenterPoint;
                arcPoint = normal.ArcPoint;
                endPoint = normal.EndPoint;
                tessellation = normal.ArcTessellation;
                midOrdinate = normal.MidOrdinate;
                linkId = normal.LinkId;
                pointCode = normal.PointCode;
            }
            string? start = ResolvePoint(node, "StartPoint", startPoint);
            string? end = ResolvePoint(node, "EndPoint", endPoint);
            string? center = creationType == "Arc: General" ? ResolvePoint(node, "CenterPoint", centerPoint) : centerPoint;
            string? arc = creationType == "Arc: Three Points" ? ResolvePoint(node, "ArcPoint", arcPoint) : arcPoint;
            string[] args =
            [
                Arg(graph, tessellation, issues, node.Id, "ArcTessellation"),
                Arg(graph, midOrdinate, issues, node.Id, "MidOrdinate")
            ];
            Node exported = node switch
            {
                AuxiliaryCurveNode auxiliaryCurveNode => auxiliaryCurveNode with { StartPoint = start ?? "", CenterPoint = center ?? "", ArcPoint = arc ?? "", EndPoint = end ?? "" },
                CurveNode normal => normal with { StartPoint = start ?? "", CenterPoint = center ?? "", ArcPoint = arc ?? "", EndPoint = end ?? "" },
                _ => throw new InvalidOperationException("unexpected curve node type")
            };
            string name = isAuxiliary ? auxiliaryLinkNames.GetValueOrDefault(node.Id) ?? "" : linkId ?? node.Id;
            if (name.Length == 0) issues.Add($"'{node.Id}' auxiliary link id was not allocated");
            else
            {
                links[node.Id] = name;
                links[name] = name;
            }
            if (!isAuxiliary && !string.IsNullOrWhiteSpace(pointCode))
                issues.Add($"'{node.Id}' PointCode (SAC CreateCurve does not expose a point-code output)");
            acts.Add(new Act(Kind.Curve, exported, name, args, isAuxiliary ? "Aux" : null));
        }

        void AddDaylightRounding(DaylightRoundingNode node)
        {
            string? sourceLink = GeometryReference(graph, node, "DaylightLink", node.DaylightLink, expectPoint: false,
                nodes: byId, earlierPoints: points, earlierLinks: links, issues: issues);
            string? surface = IsSet(node.SurfaceTarget) ? node.SurfaceTarget : null;
            if (sourceLink == null) issues.Add($"'{node.Id}' DaylightLink is required");
            if (surface == null) issues.Add($"'{node.Id}' SurfaceTarget is required");
            else if (!graph.Targets.Contains(surface, StringComparer.OrdinalIgnoreCase))
                issues.Add($"'{node.Id}' SurfaceTarget '{surface}' is not a target");
            var surfaceDefinition = graph.TargetParameters.FirstOrDefault(target =>
                string.Equals(target.Name, surface, StringComparison.OrdinalIgnoreCase));
            if (surfaceDefinition != null && surfaceDefinition.Type != TargetParameterType.Surface)
                issues.Add($"'{node.Id}' SurfaceTarget '{surface}' has type {surfaceDefinition.Type}, expected {TargetParameterType.Surface}");
            if (!DaylightRoundingNode.RoundOptions.Contains(node.RoundOption, StringComparer.Ordinal))
                issues.Add($"'{node.Id}' unknown RoundOption '{node.RoundOption}'");
            if (!DaylightRoundingNode.RoundByOptions.Contains(node.RoundBy, StringComparer.Ordinal))
                issues.Add($"'{node.Id}' unknown RoundBy '{node.RoundBy}'");
            string[] args =
            [
                Arg(graph, node.RoundParameter, issues, node.Id, "RoundParameter"),
                Arg(graph, node.Tessellation, issues, node.Id, "Tessellation")
            ];
            string linkName = node.LinkId ?? node.Id;
            links[node.Id] = linkName;
            links[linkName] = linkName;
            points.Add(node.StartPointName);
            points.Add(node.EndPointName);
            acts.Add(new Act(Kind.DaylightRounding, node with { DaylightLink = sourceLink ?? "", SurfaceTarget = surface ?? "" },
                linkName, args, null));
        }

        void AddFilletArc(FilletArcNode node)
        {
            string? firstLink = ResolveLink(node, "FirstLink", node.FirstLink);
            string? secondLink = ResolveLink(node, "SecondLink", node.SecondLink);
            if (string.IsNullOrWhiteSpace(firstLink)) issues.Add($"'{node.Id}' FirstLink is required");
            if (string.IsNullOrWhiteSpace(secondLink)) issues.Add($"'{node.Id}' SecondLink is required");
            if (firstLink != null && secondLink != null && string.Equals(firstLink, secondLink, StringComparison.OrdinalIgnoreCase))
                issues.Add($"'{node.Id}' FirstLink and SecondLink must be different");
            if (!FilletArcNode.RoundByOptions.Contains(node.RoundBy, StringComparer.Ordinal))
                issues.Add($"'{node.Id}' unknown RoundBy '{node.RoundBy}'");
            string[] args =
            [
                Arg(graph, node.RoundParameter, issues, node.Id, "RoundParameter"),
                Arg(graph, node.Tessellation, issues, node.Id, "Tessellation")
            ];
            string linkName = node.LinkId ?? node.Id;
            links[node.Id] = linkName;
            links[linkName] = linkName;
            points.Add(node.StartPointName);
            points.Add(node.EndPointName);
            acts.Add(new Act(Kind.FilletArc, node with { FirstLink = firstLink ?? "", SecondLink = secondLink ?? "" },
                linkName, args, null));
        }

        void AddOffsetGeometry(OffsetGeometryNode node)
        {
            string[] sourceLinks = ResolveLinkList(node, "Links", node.Links);
            if (sourceLinks.Length == 0) issues.Add($"'{node.Id}' Links is required");
            string[] exportedLinks = sourceLinks.Where(links.ContainsKey).Select(link => links[link]).ToArray();
            foreach (string link in sourceLinks.Where(link => !links.ContainsKey(link)))
                issues.Add($"'{node.Id}' link '{link}' is not an earlier link");
            string[] args = [Arg(graph, node.OffsetDistance, issues, node.Id, "OffsetDistance")];
            string linkName = node.LinkId ?? node.Id;
            string[] outputLinkIds = GraphEditor.OffsetOutputLinkIds(graph, node).ToArray();
            offsetOutputLinkIds[node.Id] = outputLinkIds;
            foreach (string outputLinkId in outputLinkIds)
                links[outputLinkId] = outputLinkId;
            links[node.Id] = linkName;
            links[linkName] = linkName;
            points.Add(node.StartPointName);
            points.Add(node.EndPointName);
            acts.Add(new Act(Kind.OffsetGeometry, node with { Links = string.Join(",", exportedLinks) }, linkName, args, null));
        }

        void AddLoopGeometry(LoopGeometryNode node)
        {
            string[] sourceLinks = ResolveLinkList(node, "Links", node.Links);
            if (sourceLinks.Length == 0) issues.Add($"'{node.Id}' Links is required");
            string[] exportedLinks = sourceLinks.Where(links.ContainsKey).Select(link => links[link]).ToArray();
            foreach (string link in sourceLinks.Where(link => !links.ContainsKey(link)))
                issues.Add($"'{node.Id}' link '{link}' is not an earlier link");
            string repetition = Arg(graph, node.LoopRepetition, issues, node.Id, "LoopRepetition");
            string? surface = IsSet(node.SurfaceTarget) ? node.SurfaceTarget : null;
            if (surface != null && !graph.Targets.Contains(surface, StringComparer.OrdinalIgnoreCase))
                issues.Add($"'{node.Id}' SurfaceTarget '{surface}' is not a target");
            var surfaceDefinition = graph.TargetParameters.FirstOrDefault(target =>
                string.Equals(target.Name, surface, StringComparison.OrdinalIgnoreCase));
            if (surfaceDefinition != null && surfaceDefinition.Type != TargetParameterType.Surface)
                issues.Add($"'{node.Id}' SurfaceTarget '{surface}' has type {surfaceDefinition.Type}, expected {TargetParameterType.Surface}");
            string linkName = node.LinkId ?? node.Id;
            var outputLinkIds = new List<string> { linkName };
            if (string.IsNullOrWhiteSpace(surface) &&
                double.TryParse(node.LoopRepetition, NumberStyles.Float, CultureInfo.InvariantCulture, out double repetitions) &&
                double.IsFinite(repetitions) && repetitions is >= 1 and <= 100 && repetitions == Math.Truncate(repetitions))
            {
                while (outputLinkIds.Count < (int)repetitions)
                {
                    string generatedId = GraphEditor.NewId(graph, "L", links.Keys.Concat(links.Values).Concat(outputLinkIds));
                    outputLinkIds.Add(generatedId);
                    links[generatedId] = generatedId;
                }
                loopOutputLinkIds[node.Id] = outputLinkIds.ToArray();
            }
            else
                loopOutputLinkIds[node.Id] = Array.Empty<string>();
            links[node.Id] = linkName;
            links[linkName] = linkName;
            points.Add(node.StartPointName);
            points.Add(node.EndPointName);
            acts.Add(new Act(Kind.LoopGeometry, node with { Links = string.Join(",", exportedLinks), SurfaceTarget = surface },
                linkName, [repetition], null));
        }

        void AddGetMarkPoint(GetMarkPointNode node)
        {
            if (string.IsNullOrWhiteSpace(node.MarkName)) issues.Add($"'{node.Id}' MarkName is required");
            string? fromPoint = ResolvePoint(node, "From", node.From ?? "Origin");
            string pointName = GraphEditor.PointOutputId(node);
            string[] args =
            [
                Arg(graph, node.Dx, issues, node.Id, "Dx"),
                Arg(graph, node.Dy, issues, node.Id, "Dy")
            ];
            acts.Add(new Act(Kind.GetMarkPoint, node with { From = fromPoint }, pointName, args, null));
            points.Add(node.Id);
            points.Add(pointName);
        }

        void VisitChain(string? start, string? continuation)
        {
            var path = new List<string>();
            string? currentId = start;
            try
            {
                while (currentId != null)
                {
                    if (string.Equals(currentId, continuation, StringComparison.OrdinalIgnoreCase)) return;
                    if (!byId.TryGetValue(currentId, out var node)) { issues.Add($"node '{currentId}' not found"); return; }
                    if (active.Contains(currentId)) { issues.Add($"cycle at '{currentId}'"); return; }
                    if (seen.Contains(currentId))
                    {
                        if (!string.Equals(continuationByNode[currentId], continuation, StringComparison.OrdinalIgnoreCase))
                            issues.Add($"node '{currentId}' is shared by branch paths with different continuations");
                        return;
                    }
                    seen.Add(currentId);
                    active.Add(currentId);
                    path.Add(currentId);
                    continuationByNode[currentId] = continuation;
                    if (!Regex.IsMatch(node.Id, "^[A-Za-z0-9_]+$")) issues.Add($"node id '{node.Id}' (use letters, digits, underscore)");

                    if (node is BranchNode or LayoutModeNode)
                    {
                        string? thenTarget;
                        string? elseTarget;
                        string? branchNext;
                        string condition;
                        if (node is BranchNode branch)
                        {
                            condition = BranchConditionExpression(graph, branch, byId, points, links,
                                setValuesByNode, setValuesByVariable, issues);
                            thenTarget = branch.Then;
                            elseTarget = branch.Else;
                            branchNext = branch.Next;
                        }
                        else
                        {
                            var layoutMode = (LayoutModeNode)node;
                            condition = "[SA.IsLayout]";
                            thenTarget = layoutMode.Layout;
                            elseTarget = layoutMode.Normal;
                            branchNext = layoutMode.Next;
                        }

                        acts.Add(new Act(Kind.Branch, node, node.Id, new[] { condition }, null));
                        string? branchContinuation = branchNext ?? continuation;
                        edges[node.Id] = new FlowEdges(null,
                            ExecutableTarget(thenTarget, branchContinuation),
                            ExecutableTarget(elseTarget, branchContinuation));

                        var incomingPoints = new HashSet<string>(points, StringComparer.OrdinalIgnoreCase);
                        var incomingLinks = new Dictionary<string, string>(links, StringComparer.OrdinalIgnoreCase);
                        var incomingSetNodes = new Dictionary<string, string>(setValuesByNode, StringComparer.OrdinalIgnoreCase);
                        var incomingSetVariables = new Dictionary<string, string>(setValuesByVariable, StringComparer.OrdinalIgnoreCase);

                        VisitChain(thenTarget, branchContinuation);
                        var thenPoints = new HashSet<string>(points, StringComparer.OrdinalIgnoreCase);
                        var thenLinks = new Dictionary<string, string>(links, StringComparer.OrdinalIgnoreCase);
                        var thenSetNodes = new Dictionary<string, string>(setValuesByNode, StringComparer.OrdinalIgnoreCase);
                        var thenSetVariables = new Dictionary<string, string>(setValuesByVariable, StringComparer.OrdinalIgnoreCase);

                        points.Clear();
                        points.UnionWith(incomingPoints);
                        links.Clear();
                        foreach (var item in incomingLinks) links.Add(item.Key, item.Value);
                        setValuesByNode.Clear();
                        foreach (var item in incomingSetNodes) setValuesByNode.Add(item.Key, item.Value);
                        setValuesByVariable.Clear();
                        foreach (var item in incomingSetVariables) setValuesByVariable.Add(item.Key, item.Value);

                        VisitChain(elseTarget, branchContinuation);

                        var elsePoints = new HashSet<string>(points, StringComparer.OrdinalIgnoreCase);
                        var elseLinks = new Dictionary<string, string>(links, StringComparer.OrdinalIgnoreCase);
                        var elseSetNodes = new Dictionary<string, string>(setValuesByNode, StringComparer.OrdinalIgnoreCase);
                        var elseSetVariables = new Dictionary<string, string>(setValuesByVariable, StringComparer.OrdinalIgnoreCase);

                        points.Clear();
                        points.UnionWith(thenPoints.Where(elsePoints.Contains));
                        links.Clear();
                        foreach (var item in thenLinks.Where(item => elseLinks.TryGetValue(item.Key, out string? value) && value == item.Value))
                            links.Add(item.Key, item.Value);
                        setValuesByNode.Clear();
                        foreach (var item in thenSetNodes.Where(item => elseSetNodes.TryGetValue(item.Key, out string? value) && value == item.Value))
                            setValuesByNode.Add(item.Key, item.Value);
                        setValuesByVariable.Clear();
                        foreach (var item in thenSetVariables.Where(item => elseSetVariables.TryGetValue(item.Key, out string? value) && value == item.Value))
                            setValuesByVariable.Add(item.Key, item.Value);

                        if (branchNext == null) return;
                        currentId = branchNext;
                        continue;
                    }

                    switch (node)
                    {
                case AuxiliaryIntersectionNode intersection:
                    AddIntersection(intersection, isAuxiliary: true);
                    break;
                case IntersectionPointNode intersection:
                    AddIntersection(intersection, isAuxiliary: false);
                    break;
                case AuxiliarySurfaceLinkNode surfaceLink:
                    AddSurfaceLink(surfaceLink, isAuxiliary: true);
                    break;
                case SurfaceLinkNode surfaceLink:
                    AddSurfaceLink(surfaceLink, isAuxiliary: false);
                    break;
                case AuxiliaryCurveNode curve:
                    AddCurve(curve, isAuxiliary: true);
                    break;
                case CurveNode curve:
                    AddCurve(curve, isAuxiliary: false);
                    break;
                case DaylightRoundingNode rounding:
                    AddDaylightRounding(rounding);
                    break;
                case FilletArcNode fillet:
                    AddFilletArc(fillet);
                    break;
                case OffsetGeometryNode offset:
                    AddOffsetGeometry(offset);
                    break;
                case LoopGeometryNode loop:
                    AddLoopGeometry(loop);
                    break;
                case AuxiliaryMarkPointNode markPoint:
                    issues.Add($"'{markPoint.Id}' auxiliary mark point (SAC activity markup not verified)");
                    break;
                case GetMarkPointNode markPoint:
                    AddGetMarkPoint(markPoint);
                    break;
                case PointNode p:
                    string? fromPoint = GeometryReference(graph, p, "From", p.From, expectPoint: true,
                        nodes: byId, earlierPoints: points, earlierLinks: links, issues: issues);
                    var args = new List<string>();
                    string geometry = p.GeometryType == "Delta X and Delta Y" && p.Slope != null ? "Slope and Delta X" : p.GeometryType;
                    switch (geometry)
                    {
                        case "Angle and Delta X":
                            args.Add(PointArg(graph, p, "Angle", p.Angle ?? "0", byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            args.Add(PointArg(graph, p, "Dx", p.Dx, byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            break;
                        case "Angle and Delta Y":
                            args.Add(PointArg(graph, p, "Angle", p.Angle ?? "0", byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            args.Add(PointArg(graph, p, "Dy", p.Dy, byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            break;
                        case "Angle and Distance":
                            args.Add(PointArg(graph, p, "Angle", p.Angle ?? "0", byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            args.Add(PointArg(graph, p, "Distance", p.Distance ?? "0", byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            break;
                        case "Interpolate Point":
                            args.Add(GeometryReference(graph, p, "DestinationPoint", p.DestinationPoint ?? p.ReferencePoint,
                                expectPoint: true, nodes: byId, earlierPoints: points, earlierLinks: links, issues: issues) ?? "");
                            if (p.ValueInputs?.ContainsKey("InterpolateParameter") == true)
                                issues.Add($"'{p.Id}' InterpolateParameter input (not written yet)");
                            break;
                        case "Slope and Delta X":
                            args.Add(PointArg(graph, p, "Slope", p.Slope ?? "0", byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            args.Add(PointArg(graph, p, "Dx", p.Dx, byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            break;
                        case "Slope and Delta Y":
                            args.Add(PointArg(graph, p, "Slope", p.Slope ?? "0", byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            args.Add(PointArg(graph, p, "Dy", p.Dy, byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            break;
                        case "Delta X on Surface":
                            args.Add(PointArg(graph, p, "Dx", p.Dx, byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            break;
                        case "Slope to Surface":
                            args.Add(PointArg(graph, p, "Slope", p.Slope ?? "0", byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            args.Add(PointArg(graph, p, "Dx", p.Dx, byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            break;
                        default:
                            args.Add(PointArg(graph, p, "Dx", p.Dx, byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            args.Add(PointArg(graph, p, "Dy", p.Dy, byId, points, links, setValuesByNode, setValuesByVariable, issues));
                            break;
                    }
                    if (fromPoint != null && (!points.Contains(fromPoint) || string.Equals(fromPoint, p.Id, StringComparison.OrdinalIgnoreCase))) issues.Add($"'{p.Id}' From '{fromPoint}' is not an earlier point");
                    bool auxiliaryPoint = p is AuxiliaryPointNode;
                    if (auxiliaryPoint && (p.Code != null || p.LinkCode != null))
                        issues.Add($"'{p.Id}' auxiliary point cannot export point or link codes");
                    bool makesLink = auxiliaryPoint ? ((AuxiliaryPointNode)p).AddLink : p.LinkCode != null;
                    if (makesLink && fromPoint == null) issues.Add($"'{p.Id}' links but has no From point");
                    string? linkName = null;
                    if (makesLink)
                    {
                        linkName = auxiliaryPoint ? auxiliaryLinkNames.GetValueOrDefault(p.Id) : p.LinkId ?? p.Id;
                        if (linkName == null) issues.Add($"'{p.Id}' auxiliary link id was not allocated");
                        else
                        {
                            links[p.Id] = linkName;
                            links[linkName] = linkName;
                        }
                        if (!auxiliaryPoint && p.LinkId != null) links[p.LinkId] = linkName ?? p.Id;
                    }
                    acts.Add(new Act(Kind.Point, p with { From = fromPoint }, linkName ?? "", args.ToArray(), null));
                    points.Add(p.Id);
                    points.Add(GraphEditor.PointOutputId(p));
                    break;

                case SetNode set when hasConnectedData:
                    string setExpression = ExpandSetVariables(set.Value, setValuesByVariable);
                    try { Expression.Compile(setExpression); }
                    catch (FormatException ex) { issues.Add($"'{set.Id}' Value '{set.Value}': {ex.Message}"); }
                    setValuesByNode[set.Id] = setExpression;
                    setValuesByVariable[set.Variable] = setExpression;
                    break;

                case LinkNode l:
                    string startPoint = ResolvePoint(l, "Start", l.Start) ?? "";
                    string endPoint = ResolvePoint(l, "End", l.End) ?? "";
                    if (!points.Contains(startPoint)) issues.Add($"'{l.Id}' Start '{startPoint}' is not an earlier point");
                    if (!points.Contains(endPoint)) issues.Add($"'{l.Id}' End '{endPoint}' is not an earlier point");
                    bool auxiliaryLink = l is AuxiliaryLinkNode;
                    string name = auxiliaryLink ? auxiliaryLinkNames.GetValueOrDefault(l.Id) ?? "" : l.Id;
                    if (auxiliaryLink && name.Length == 0) issues.Add($"'{l.Id}' auxiliary link id was not allocated");
                    links[l.Id] = name;
                    if (name.Length > 0) links[name] = name;
                    acts.Add(new Act(Kind.Link, l with { Start = startPoint, End = endPoint }, name, Array.Empty<string>(), null));
                    break;

                case ShapeNode sh:
                    string[] ids = ResolveLinkList(sh, "Links", sh.Links);
                    bool hasConnectedLinks = GraphEditor.DataInputEdges(sh)
                        .Any(edge => GraphEditor.IsMultiLinkInput(sh, edge.Input));

                    if (ids.Length < 2) issues.Add($"'{sh.Id}' a shape needs at least 2 links");
                    foreach (string linkId in ids.Where(x => !links.ContainsKey(x)))
                        issues.Add($"'{sh.Id}' link '{linkId}' is not an earlier link");
                    if (!hasConnectedLinks && ids.Length >= 2 && GraphEditor.ShapeProblem(graph, sh) is { } shapeProblem)
                        issues.Add($"'{sh.Id}' {shapeProblem}");
                    acts.Add(new Act(Kind.Shape, sh, sh.Id, ids.Where(links.ContainsKey).Select(x => links[x]).ToArray(), null));
                    break;

                case OutputNode o:
                    var target = graph.Parameters.FirstOrDefault(p => p.Name == o.Parameter);
                    if (target == null || target.Direction != ParamDirection.Out) issues.Add($"'{o.Id}' '{o.Parameter}' is not an Out parameter");
                    acts.Add(new Act(Kind.Output, o, o.Parameter, new[] { Arg(graph, o.Value, issues, o.Id, "Value") }, null));
                    break;

                    default:
                        issues.Add($"{node.GetType().Name.Replace("Node", "")} node '{currentId}' (not written yet)");
                        return;
                    }
                    string? nextId = node.Next ?? continuation;
                    edges[node.Id] = new FlowEdges(ExecutableTarget(nextId, null), null, null);
                    currentId = nextId;
                }
            }
            finally
            {
                foreach (string visitedId in path) active.Remove(visitedId);
            }
        }

        if (id != null) VisitChain(id, null);
        //return new Plan(parameters, acts, side, ExecutableTarget(graph.Entry, null) ?? graph.Entry, edges);
        return new Plan(parameters, acts, side, ExecutableTarget(graph.Entry, null) ?? graph.Entry,
            edges, targetKinds);
    }

    private static string? GeometryReference(Graph graph, Node consumer, string field, string? fallback, bool expectPoint,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints,
        IReadOnlyDictionary<string, string> earlierLinks, List<string> issues, string? outputPortOverride = null,
        bool resolveFallbackAsConnection = false)
    {
        string? sourceId = null;
        bool connected = consumer.DataInputs?.TryGetValue(field, out sourceId) == true;
        if (!connected && !resolveFallbackAsConnection) return fallback;
        if (!connected) sourceId = fallback;
        string? outputPort = connected ? consumer.DataInputPorts?.GetValueOrDefault(field) : outputPortOverride;
        if (sourceId == null) return fallback;
        if (sourceId == null || !TryResolveElementReference(sourceId, outputPort, nodes, earlierPoints, earlierLinks,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), out string reference, out bool isPoint) || isPoint != expectPoint)
        {
            string kind = expectPoint ? "Point" : "Link";
            issues.Add($"'{consumer.Id}' {field}: connected source '{sourceId}' is not an earlier {kind}");
            return fallback;
        }
        return reference;
    }

    private static string PointArg(Graph graph, PointNode point, string field, string fallback,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable,
        List<string> issues)
    {
        if (point.ValueInputs?.TryGetValue(field, out string? sourceId) == true)
        {
            string expression = DataOutputExpression(graph, sourceId, point.ValueInputPorts?.GetValueOrDefault(field), nodes, earlierPoints, earlierLinks,
                setValuesByNode, setValuesByVariable, issues, point.Id, field,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            return IsNumber(expression) ? expression : $"[{expression}]";
        }

        string expanded = ExpandSetVariables(fallback, setValuesByVariable);
        return Arg(graph, expanded, issues, point.Id, field, slopeContext: field == "Slope");
    }

    private static string DataOutputExpression(Graph graph, string sourceId, string? outputPort,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable,
        List<string> issues, string consumerId, string field, HashSet<string> active)
    {
        if (!active.Add(sourceId))
        {
            issues.Add($"'{consumerId}' {field}: cyclic data connection at '{sourceId}'");
            return "0";
        }

        try
        {
            if (!nodes.TryGetValue(sourceId, out Node? source))
            {
                issues.Add($"'{consumerId}' {field}: data source '{sourceId}' not found");
                return "0";
            }

            switch (source)
            {
                case SetNode set:
                    string setExpression;
                    try
                    {
                        setExpression = setValuesByNode.TryGetValue(set.Id, out string? known)
                            ? known
                            : ExpandSetOutput(set, graph.Nodes.OfType<SetNode>().ToList(), setValuesByVariable,
                                new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    }
                    catch (FormatException ex)
                    {
                        issues.Add($"'{consumerId}' {field}: {ex.Message}");
                        return "0";
                    }
                    return ArgBody(graph, setExpression, issues, consumerId, field);

                case PropertyNode property:
                    return PropertyOutputExpression(graph, property, nodes, earlierPoints, earlierLinks,
                        setValuesByNode, setValuesByVariable, issues, consumerId, field, active);

                case BaselineNode baseline:
                    string? baselineProperty = baseline.PropertyForOutputPin(outputPort);
                    return baselineProperty == null
                        ? UnsupportedOutput(issues, consumerId, field, $"'{baseline.Id}' has no numeric output '{outputPort}'")
                        : $"Baseline.{baselineProperty}";

                case SENode when SENode.TypeForOutputPin(outputPort) == SEdit.Core.DataType.Number:
                    return $"SE.{SENode.PropertyForOutputPin(outputPort)}";

                case CantNode when CantNode.TypeForOutputPin(outputPort) == SEdit.Core.DataType.Number:
                    return $"Cant.{CantNode.PropertyForOutputPin(outputPort)}";

                case MathNode math:
                    string a = MathInputExpression(graph, math, "A", math.A, nodes, earlierPoints, earlierLinks,
                        setValuesByNode, setValuesByVariable, issues, consumerId, field, active);
                    string b = MathInputExpression(graph, math, "B", math.B, nodes, earlierPoints, earlierLinks,
                        setValuesByNode, setValuesByVariable, issues, consumerId, field, active);
                    return math.Operation switch
                    {
                        "Add" => $"({a}+{b})",
                        "Subtract" => $"({a}-{b})",
                        "Multiply" => $"({a}*{b})",
                        "Divide" => $"({a}/{b})",
                        "Modulo" => $"({a} Mod {b})",
                        "Min" => $"Math.Min({a},{b})",
                        "Max" => $"Math.Max({a},{b})",
                        _ => UnsupportedOutput(issues, consumerId, field, $"unknown Math operation '{math.Operation}'")
                    };

                default:
                    issues.Add($"'{consumerId}' {field}: '{sourceId}' does not have an exportable numeric output");
                    return "0";
            }
        }
        finally
        {
            active.Remove(sourceId);
        }
    }

    private static string MathInputExpression(Graph graph, MathNode math, string input, string fallback,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable,
        List<string> issues, string consumerId, string field, HashSet<string> active)
    {
        if (math.DataInputs?.TryGetValue(input, out string? sourceId) == true)
            return DataOutputExpression(graph, sourceId, math.DataInputPorts?.GetValueOrDefault(input), nodes, earlierPoints, earlierLinks,
                setValuesByNode, setValuesByVariable, issues, consumerId, field, active);

        return ArgBody(graph, ExpandSetVariables(fallback, setValuesByVariable), issues, math.Id, input);
    }

    private static string BranchConditionExpression(Graph graph, BranchNode branch,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable, List<string> issues)
    {
        if (branch.DataInputs?.TryGetValue("Condition", out string? sourceId) == true)
            return $"[{BooleanDataOutputExpression(graph, sourceId, branch.DataInputPorts?.GetValueOrDefault("Condition"), nodes, earlierPoints, earlierLinks,
                setValuesByNode, setValuesByVariable, issues, branch.Id, "Condition",
                new HashSet<string>(StringComparer.OrdinalIgnoreCase))}]";

        string numeric = ArgBody(graph, ExpandSetVariables(branch.Condition, setValuesByVariable), issues, branch.Id, "Condition");
        return $"[({numeric}) <> 0]";
    }

    private static string BooleanDataOutputExpression(Graph graph, string sourceId, string? outputPort,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable,
        List<string> issues, string consumerId, string field, HashSet<string> active)
    {
        if (!active.Add(sourceId))
        {
            issues.Add($"'{consumerId}' {field}: cyclic data connection at '{sourceId}'");
            return "False";
        }

        try
        {
            if (!nodes.TryGetValue(sourceId, out Node? source))
            {
                issues.Add($"'{consumerId}' {field}: data source '{sourceId}' not found");
                return "False";
            }

            if (source is SENode && SENode.TypeForOutputPin(outputPort) == SEdit.Core.DataType.Boolean)
                return $"SE.{SENode.PropertyForOutputPin(outputPort)}";
            if (source is CantNode && CantNode.TypeForOutputPin(outputPort) == SEdit.Core.DataType.Boolean)
                return $"Cant.{CantNode.PropertyForOutputPin(outputPort)}";

            if (source is LogicNode logic)
            {
                string a;
                string b;
                if (logic.Operation is "And" or "Or" or "Not")
                {
                    a = BooleanInputExpression(graph, logic, "A", logic.A, nodes, earlierPoints, earlierLinks,
                        setValuesByNode, setValuesByVariable, issues, consumerId, field, active);
                    if (logic.Operation == "Not") return $"(Not {a})";
                    b = BooleanInputExpression(graph, logic, "B", logic.B, nodes, earlierPoints, earlierLinks,
                        setValuesByNode, setValuesByVariable, issues, consumerId, field, active);
                    return logic.Operation == "And" ? $"({a} AndAlso {b})" : $"({a} OrElse {b})";
                }

                a = NumericDataInputExpression(graph, logic, "A", logic.A, nodes, earlierPoints, earlierLinks,
                    setValuesByNode, setValuesByVariable, issues, consumerId, field, active);
                b = NumericDataInputExpression(graph, logic, "B", logic.B, nodes, earlierPoints, earlierLinks,
                    setValuesByNode, setValuesByVariable, issues, consumerId, field, active);
                string op = logic.Operation switch
                {
                    "Greater" => ">",
                    "GreaterOrEqual" => ">=",
                    "Equal" => "=",
                    "NotEqual" => "<>",
                    "LessOrEqual" => "<=",
                    "Less" => "<",
                    _ => "?"
                };
                if (op == "?")
                {
                    issues.Add($"'{consumerId}' {field}: unknown Logic operation '{logic.Operation}'");
                    return "False";
                }
                return $"({a} {op} {b})";
            }

            if (source is PropertyNode property)
            {
                string? elementId = property.DataInputs?.GetValueOrDefault("Element");
                string? elementPort = property.DataInputPorts?.GetValueOrDefault("Element");
                if (elementId == null || !TryResolveElementReference(elementId, elementPort, nodes,
                        earlierPoints, earlierLinks, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                        out string elementReference, out _))
                    return UnsupportedOutput(issues, consumerId, field, $"'{property.Id}' needs an earlier Point or Link element input");

                if (property.Property == "IsValid") return $"{elementReference}.IsValid";
                if (property.Property == "HasIntersection")
                {
                    string? otherId = property.DataInputs?.GetValueOrDefault("OtherLink");
                    string? otherPort = property.DataInputPorts?.GetValueOrDefault("OtherLink");
                    if (otherId == null || !TryResolveElementReference(otherId, otherPort, nodes,
                            earlierPoints, earlierLinks, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                            out string otherReference, out bool otherIsPoint) || otherIsPoint)
                        return UnsupportedOutput(issues, consumerId, field, $"'{property.Id}' needs a Link OtherLink input");
                    return $"{elementReference}.HasIntersection({otherReference}, {property.ExtendLink1.ToString()}, {property.ExtendLink2.ToString()})";
                }
            }

            return UnsupportedOutput(issues, consumerId, field, $"'{sourceId}' does not have an exportable Boolean output");
        }
        finally
        {
            active.Remove(sourceId);
        }
    }

    private static string BooleanInputExpression(Graph graph, LogicNode logic, string input, string fallback,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable,
        List<string> issues, string consumerId, string field, HashSet<string> active)
    {
        if (logic.DataInputs?.TryGetValue(input, out string? sourceId) == true)
            return BooleanDataOutputExpression(graph, sourceId, logic.DataInputPorts?.GetValueOrDefault(input), nodes, earlierPoints, earlierLinks,
                setValuesByNode, setValuesByVariable, issues, consumerId, field, active);
        string numeric = ArgBody(graph, ExpandSetVariables(fallback, setValuesByVariable), issues, logic.Id, input);
        return $"(({numeric}) <> 0)";
    }

    private static string NumericDataInputExpression(Graph graph, LogicNode logic, string input, string fallback,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable,
        List<string> issues, string consumerId, string field, HashSet<string> active)
    {
        if (logic.DataInputs?.TryGetValue(input, out string? sourceId) == true)
            return DataOutputExpression(graph, sourceId, logic.DataInputPorts?.GetValueOrDefault(input), nodes, earlierPoints, earlierLinks,
                setValuesByNode, setValuesByVariable, issues, consumerId, field, active);
        return ArgBody(graph, ExpandSetVariables(fallback, setValuesByVariable), issues, logic.Id, input);
    }

    private static string PropertyOutputExpression(Graph graph, PropertyNode property,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable,
        List<string> issues, string consumerId, string field, HashSet<string> active)
    {
        string? elementId = property.DataInputs?.GetValueOrDefault("Element");
        string? elementPort = property.DataInputPorts?.GetValueOrDefault("Element");
        if (elementId == null || !TryResolveElementReference(elementId, elementPort, nodes, earlierPoints, earlierLinks,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), out string elementReference, out bool isPoint))
            return UnsupportedOutput(issues, consumerId, field, $"'{property.Id}' needs an earlier Point or Link element input");

        if (isPoint)
        {
            return property.Property switch
            {
                "X" or "Y" or "Offset" or "Elevation" => $"{elementReference}.{property.Property}",
                "DistanceTo" or "SlopeTo" => PointMethodExpression(property, elementReference, nodes, earlierPoints,
                    earlierLinks, issues, consumerId, field),
                _ => UnsupportedOutput(issues, consumerId, field, $"'{property.Property}' is not a numeric Point property")
            };
        }

        return property.Property switch
        {
            "Slope" or "Length" or "XLength" or "YLength" or "MaxY" or "MinY"
                or "LinearRegressionSlope" or "LinearRegressionInterceptY" => $"{elementReference}.{property.Property}",
            "MaxInterceptY" or "MinInterceptY" => LinkMethodExpression(graph, property, elementReference, nodes,
                earlierPoints, earlierLinks, setValuesByNode, setValuesByVariable, issues, consumerId, field, active),
            _ => UnsupportedOutput(issues, consumerId, field, $"'{property.Property}' is not a numeric Link property")
        };
    }

    private static string PointMethodExpression(PropertyNode property, string elementReference,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        List<string> issues, string consumerId, string field)
    {
        string? otherId = property.DataInputs?.GetValueOrDefault("OtherPoint");
        string? otherPort = property.DataInputPorts?.GetValueOrDefault("OtherPoint");
        if (otherId == null || !TryResolveElementReference(otherId, otherPort, nodes, earlierPoints, earlierLinks,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), out string otherReference, out bool otherIsPoint) || !otherIsPoint)
            return UnsupportedOutput(issues, consumerId, field, $"'{property.Id}' needs a Point OtherPoint input");
        return $"{elementReference}.{property.Property}({otherReference})";
    }

    private static string LinkMethodExpression(Graph graph, PropertyNode property, string elementReference,
        IReadOnlyDictionary<string, Node> nodes, HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        Dictionary<string, string> setValuesByNode, Dictionary<string, string> setValuesByVariable,
        List<string> issues, string consumerId, string field, HashSet<string> active)
    {
        string slope = property.DataInputs?.TryGetValue("Slope", out string? sourceId) == true
            ? DataOutputExpression(graph, sourceId, property.DataInputPorts?.GetValueOrDefault("Slope"), nodes, earlierPoints, earlierLinks, setValuesByNode,
                setValuesByVariable, issues, consumerId, field, active)
             : ArgBody(graph, ExpandSetVariables(property.Slope, setValuesByVariable), issues, property.Id, "Slope", slopeContext: true);
        return $"{elementReference}.{property.Property}({slope})";
    }

    private static bool TryResolveElementReference(string id, string? outputPort, IReadOnlyDictionary<string, Node> nodes,
        HashSet<string> earlierPoints, IReadOnlyDictionary<string, string> earlierLinks,
        HashSet<string> active, out string reference, out bool isPoint)
    {
        reference = "";
        isPoint = false;
        if (!active.Add(id) || !nodes.TryGetValue(id, out Node? node)) return false;
        try
        {
            switch (node)
            {
                case PointNode point when outputPort == PointNode.LinkOutputPin && point.LinkCode != null &&
                    point.From != null && earlierLinks.TryGetValue(id, out string? linkName):
                    reference = linkName;
                    return true;
                case PointNode point when (outputPort is null or PointNode.PointOutputPin) && earlierPoints.Contains(id):
                    reference = GraphEditor.PointOutputId(point);
                    isPoint = true;
                    return true;
                case LoopGeometryNode loop when outputPort == LoopGeometryNode.LastPointOutputPin && earlierPoints.Contains(loop.EndPointName):
                    reference = loop.EndPointName;
                    isPoint = true;
                    return true;
                case LinkNode when earlierLinks.TryGetValue(id, out string? linkName):
                    reference = linkName;
                    return true;
                case PropertyNode { Property: "StartPoint" or "EndPoint" } endpoint:
                    string? linkId = endpoint.DataInputs?.GetValueOrDefault("Element");
                    string? linkPort = endpoint.DataInputPorts?.GetValueOrDefault("Element");
                    if (linkId == null || !TryResolveElementReference(linkId, linkPort, nodes, earlierPoints, earlierLinks, active,
                            out string linkReference, out bool linkIsPoint) || linkIsPoint) return false;
                    reference = $"{linkReference}.{endpoint.Property}";
                    isPoint = true;
                    return true;
                default:
                    return false;
            }
        }
        finally
        {
            active.Remove(id);
        }
    }

    private static string UnsupportedOutput(List<string> issues, string consumerId, string field, string message)
    {
        issues.Add($"'{consumerId}' {field}: {message}");
        return "0";
    }

    private static string ArgBody(Graph graph, string text, List<string> issues, string nodeId, string field, bool slopeContext = false)
    {
        string argument = Arg(graph, text, issues, nodeId, field, slopeContext);
        return argument.Length > 1 && argument[0] == '[' && argument[^1] == ']'
            ? argument[1..^1]
            : argument;
    }

    private static string ExpandSetOutput(SetNode source, IReadOnlyList<SetNode> sets,
        Dictionary<string, string> knownValues, HashSet<string> active)
    {
        if (!active.Add(source.Id)) throw new FormatException($"cyclic Set Variable calculation at '{source.Id}'");
        try
        {
            return Regex.Replace(source.Value, @"[A-Za-z_][A-Za-z0-9_]*", match =>
            {
                int next = match.Index + match.Length;
                while (next < source.Value.Length && char.IsWhiteSpace(source.Value[next])) next++;
                if (next < source.Value.Length && source.Value[next] == '(') return match.Value;
                if (knownValues.TryGetValue(match.Value, out string? known)) return $"({known})";

                var matches = sets.Where(set => string.Equals(set.Variable, match.Value, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 1) return $"({ExpandSetOutput(matches[0], sets, knownValues, active)})";
                if (matches.Count > 1) throw new FormatException($"ambiguous Set Variable '{match.Value}'");
                return match.Value;
            });
        }
        finally
        {
            active.Remove(source.Id);
        }
    }

    private static string ExpandSetVariables(string text, Dictionary<string, string> setValuesByVariable) =>
        Regex.Replace(text, @"[A-Za-z_][A-Za-z0-9_]*", match =>
        {
            int next = match.Index + match.Length;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            if (next < text.Length && text[next] == '(') return match.Value;
            return setValuesByVariable.TryGetValue(match.Value, out string? expression)
                ? $"({expression})"
                : match.Value;
        });

    private static bool PlainNumber(double value) =>
        double.IsFinite(value) && !value.ToString("R", CultureInfo.InvariantCulture).Contains('E');

    private static string Num(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A plain number stays as it is; anything else becomes a Visual Basic expression in [ ].</summary>
    private static string Arg(Graph graph, string text, List<string> issues, string nodeId, string field, bool slopeContext = false)
    {
        text = text.Trim();
        if (IsNumber(text)) return text;
        try
        {
            Expression.Compile(text); // syntax check
            var sb = new StringBuilder();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (char.IsAsciiDigit(c) || c == '.')
                {
                    int start = i;
                    while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.')) i++;
                    sb.Append(text, start, i - start);
                }
                else if (char.IsAsciiLetter(c) || c == '_')
                {
                    int start = i;
                    while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_')) i++;
                    string name = text[start..i];
                    if (name is "true" or "false")
                    {
                        sb.Append(name == "true" ? "1" : "0");
                        continue;
                    }
                    if (i < text.Length && text[i] == '.')
                    {
                        i++;
                        int memberStart = i;
                        while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_')) i++;
                        string member = text[memberStart..i];
                        bool pointMember = graph.Nodes.OfType<PointNode>().Any(point => string.Equals(point.Id, name, StringComparison.OrdinalIgnoreCase)) &&
                            member is "X" or "Y" or "Offset" or "Elevation";
                        bool targetMember = graph.Targets.Contains(name, StringComparer.OrdinalIgnoreCase) &&
                            member is "IsValid" or "Offset" or "Elevation";
                        if (!pointMember && !targetMember)
                            throw new FormatException($"'{name}.{member}' (unsupported member)");
                        sb.Append(name).Append('.').Append(member);
                        continue;
                    }
                    var choice = graph.Parameters.SelectMany(parameter => parameter.Choices ?? new())
                        .FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (choice != null)
                    {
                        sb.Append(Num(choice.Value));
                        continue;
                    }
                    var p = graph.Parameters.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (p == null || p.Direction != ParamDirection.In || p.Type == ParamType.String)
                        throw new FormatException($"'{name}' (only In numeric parameters can be used in expressions)");
                    sb.Append(p.Type switch
                    {
                        ParamType.Grade => $"CDbl({p.Name})",
                        ParamType.Slope when slopeContext => $"(1 / CDbl({p.Name}))",
                        ParamType.Slope => $"CDbl({p.Name})",
                        ParamType.Boolean => $"If({p.Name}, 1, 0)",
                        _ when p.Type.IsEnum() => $"CDbl({p.Name})",
                        _ => p.Name
                    });
                }
                else if ("+-*/()".Contains(c)) { sb.Append(c); i++; }
                else throw new FormatException($"'{c}' (only + - * / and brackets)");
            }
            return $"[{sb}]";
        }
        catch (FormatException ex)
        {
            issues.Add($"'{nodeId}' {field} '{text}': {ex.Message}");
            return "0";
        }
    }

    // ---- ATC and EMD ----

    private static string GroupName(Parameter p) => p.Name == "Side" ? "Side" : p.Name;

    private static string DataType(Parameter p) => p.Type switch
    {
        ParamType.String => "string",
        ParamType.Boolean => "boolean",
        ParamType.Integer => "long",
        _ when p.Type.IsEnum() => "long",
        _ => "double"
    };

    private static string ValueText(Parameter p) => p.Type switch
    {
        ParamType.String => p.Text ?? "",
        ParamType.Boolean => p.Default != 0 ? "True" : "False",
        ParamType.Integer => ((long)p.Default).ToString(CultureInfo.InvariantCulture),
        _ when p.Type.IsEnum() => ((long)p.Default).ToString(CultureInfo.InvariantCulture),
        _ => Num(p.Default)
    };

    private static string AtcParams(Plan plan)
    {
        var lines = new List<string>();
        if (plan.Side != null) lines.Add(AtcParam(plan.Side));
        foreach (var p in plan.Parameters.Where(p => p.Direction == ParamDirection.In)) lines.Add(AtcParam(p));
        if (lines.Count == 0) return "          <Params />";
        return "          <Params>" + Nl + string.Join(Nl, lines.Select(l => "            " + l)) + Nl + "          </Params>";
    }

    private static string AtcParam(Parameter p)
    {
        string display = string.IsNullOrWhiteSpace(p.Display) ? p.Name : p.Display;
        string value = ValueText(p);
        if (p.Type == ParamType.String && value.Length == 0) value = " "; // SAC writes one space for an empty string
        var sb = new StringBuilder();
        int typeInfo = p.Type switch { ParamType.Grade => 9, ParamType.Slope => 10, _ => 16 };
        sb.Append($"<{p.Name} DataType=\"{DataType(p)}\" TypeInfo=\"{typeInfo}\" DisplayName=\"{SecurityElement.Escape(display)}\" Description=\"{p.Name}\">")
          .Append(SecurityElement.Escape(value));
        if (p.Type.IsEnum())
        {
            sb.Append("<Enum>");
            var items = p.Name == "Side"
                ? new List<EnumChoice> { new("Left", 1), new("Right", 0) }   // SAC leaves "None" out of Side
                : p.Choices!;
            foreach (var c in items)
                sb.Append($"<{c.Name} DisplayName=\"{SecurityElement.Escape(c.Display ?? c.Name)}\">{(long)c.Value}</{c.Name}>");
            sb.Append("</Enum>");
        }
        sb.Append($"</{p.Name}>");
        return sb.ToString();
    }

    private static string EmdGroups(Plan plan)
    {
        var groups = plan.Parameters.Where(p => p.Type.IsEnum()).ToList();
        if (groups.Count == 0) return "    <Groups />";
        var sb = new StringBuilder("    <Groups>" + Nl);
        foreach (var p in groups)
        {
            sb.Append($"      <EnumGroup Name=\"{SecurityElement.Escape(GroupName(p))}\">").Append(Nl);
            sb.Append("        <Items>").Append(Nl);
            foreach (var c in p.Choices!)
                sb.Append($"          <EnumItem Name=\"{c.Name}\" DisplayName=\"{SecurityElement.Escape(c.Display ?? c.Name)}\" Key=\"{(long)c.Value}\" />").Append(Nl);
            sb.Append("        </Items>").Append(Nl);
            sb.Append("      </EnumGroup>").Append(Nl);
        }
        sb.Append("    </Groups>");
        return sb.ToString();
    }

    // ---- XAML ----

    private static string RootAttr(Parameter p)
    {
        string value = p.Type switch
        {
            ParamType.String => SecurityElement.Escape(p.Text ?? ""),
            ParamType.Boolean => p.Default != 0 ? "True" : "False",
            ParamType.Integer => ((long)p.Default).ToString(CultureInfo.InvariantCulture),
            ParamType.Grade => $"[new Grade({Num(p.Default)})]",
            ParamType.Slope => $"[new Slope({Num(p.Default)})]",
            _ when p.Type.IsEnum() => $"[new EnumType({(long)p.Default}, &quot;{p.Choices!.First(c => c.Value == p.Default).Name}&quot;, &quot;{SecurityElement.Escape(GroupName(p))}&quot;)]",
            _ => Num(p.Default)
        };
        return $"this:Subassembly.{p.Name}=\"{value}\"";
    }

    private static string MemberType(Parameter p)
    {
        string type = p.Type switch
        {
            ParamType.String => "x:String",
            ParamType.Boolean => "x:Boolean",
            ParamType.Integer => "x:Int32",
            ParamType.Grade => "asw:Grade",
            ParamType.Slope => "asw:Slope",
            _ when p.Type.IsEnum() => "asw:EnumType",
            _ => "x:Double"
        };
        return $"{(p.Direction == ParamDirection.Out ? "OutArgument" : "InArgument")}({type})";
    }

    private static string Member(Parameter p)
    {
        var sb = new StringBuilder();
        sb.Append($"    <x:Property Name=\"{p.Name}\" Type=\"{MemberType(p)}\">").Append(Nl);
        sb.Append("      <x:Property.Attributes>").Append(Nl);
        if (!string.IsNullOrWhiteSpace(p.Display) && p.Display != p.Name)
            sb.Append($"        <asw:DisplayName2Attribute DisplayName=\"{SecurityElement.Escape(p.Display)}\" />").Append(Nl);
        sb.Append("        <asw:EnabledFlag2Attribute EnabledFlag=\"True\" />").Append(Nl);
        sb.Append("      </x:Property.Attributes>").Append(Nl);
        sb.Append("    </x:Property>").Append(Nl);
        return sb.ToString();
    }

    private static string SurfaceTargetRootAttribute(TargetSpec target)
    {
        var vertices = target.SurfaceVertices;
        double x1 = 1000, y1 = target.Value, x2 = -1000, y2 = target.Value;
        if (vertices is { Count: >= 2 })
        {
            var ordered = vertices.OrderBy(vertex => vertex.X).ToList();
            x1 = ordered[0].X;
            y1 = ordered[0].Y;
            x2 = ordered[^1].X;
            y2 = ordered[^1].Y;
        }

        return $"this:Subassembly.{target.Name}=\"[new PreviewSurfaceTarget(&quot;{target.Name}&quot;, {target.IsEnabled}, {Num(x1)}, {Num(y1)}, {Num(x2)}, {Num(y2)})]\"";
    }

    private static string Xaml(Plan plan)
    {
        var side = plan.Side ?? new Parameter("Side", -1)
        {
            Type = ParamType.Enum,
            Choices = new() { new("Left", 1), new("Right", 0), new("None", -1) }
        };

        var rootAttrs = new List<string> { plan.Side != null ? RootAttr(side) : "this:Subassembly.Side=\"[new EnumType(-1, &quot;None&quot;, &quot;Side&quot;)]\"" };
        rootAttrs.AddRange(plan.Parameters.Where(p => p.Direction == ParamDirection.In).Select(RootAttr));
        foreach (var target in plan.Targets)
            rootAttrs.Add(target.Type switch
            {
                TargetParameterType.Offset => $"this:Subassembly.{target.Name}=\"[new PreviewOffsetTarget(&quot;{target.Name}&quot;, {target.IsEnabled}, {Num(target.Value)})]\"",
                TargetParameterType.Elevation => $"this:Subassembly.{target.Name}=\"[new PreviewElevationTarget(&quot;{target.Name}&quot;, {target.IsEnabled}, {Num(target.Value)})]\"",
                TargetParameterType.Surface => SurfaceTargetRootAttribute(target),
                _ => throw new InvalidOperationException($"Unsupported target type '{target.Type}'.")
            });

        var members = new StringBuilder("  <x:Members>" + Nl);
        members.Append("    <x:Property Name=\"Geometry\" Type=\"InOutArgument(asw:Geometry)\" />").Append(Nl);
        members.Append("    <x:Property Name=\"SubassemblyErrorCenter\" Type=\"InOutArgument(asw:SubassemblyErrorCenter)\" />").Append(Nl);
        members.Append("    <x:Property Name=\"SubassemblyRunMode\" Type=\"InOutArgument(asw:SubassemblyRunMode)\" />").Append(Nl);
        members.Append(Member(new Parameter("Side", 0) { Type = ParamType.Enum, Display = plan.Side?.Display }));
        foreach (var p in plan.Parameters) members.Append(Member(p));
        foreach (var target in plan.Targets)
            members.Append($"    <x:Property Name=\"{target.Name}\" Type=\"InArgument(asw:{target.Type switch
                {
                    TargetParameterType.Offset => "OffsetTarget",
                    TargetParameterType.Elevation => "ElevationTarget",
                    TargetParameterType.Surface => "SurfaceTarget",
                    _ => throw new InvalidOperationException($"Unsupported target type '{target.Type}'.")
                }})\">").Append(Nl)
                .Append("      <x:Property.Attributes>").Append(Nl)
                .Append($"        <asw:DisplayName2Attribute DisplayName=\"{SecurityElement.Escape(target.DisplayName)}\" />").Append(Nl)
                .Append("        <asw:EnabledFlag2Attribute EnabledFlag=\"True\" />").Append(Nl)
                .Append("      </x:Property.Attributes>").Append(Nl)
                .Append("    </x:Property>").Append(Nl);
        members.Append("  </x:Members>").Append(Nl);

        var constants = BuiltInConstants.ToDictionary(c => c.Name, c => c.Key);
        foreach (var p in plan.Parameters.Where(p => p.Choices != null))
            foreach (var c in p.Choices!) constants.TryAdd(c.Name, (int)c.Value);
        var variables = new StringBuilder();
        foreach (var (name, key) in constants.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => (c.Key, c.Value)))
            variables.Append($"      <Variable x:TypeArguments=\"asw:EnumType\" Default=\"[new EnumType({key}, &quot;{name}&quot;)]\" Modifiers=\"ReadOnly\" Name=\"{name}\" />").Append(Nl);

        int extra = Math.Max(0, plan.Acts.Count - 2) * 110;
        //var sb = new StringBuilder(Template("xaml_header.template")
        string header = Template("xaml_header.template");
        if (plan.Targets.Count > 0) // SAC adds this namespace to files with targets
            header = header.Replace(" xmlns:sads=", " xmlns:sa=\"clr-namespace:System.Activities;assembly=System.Activities\"" + Nl + " xmlns:sads=");
        var sb = new StringBuilder(header
            .Replace("{{RootAttrs}}", string.Join(" ", rootAttrs))
            .Replace("{{Members}}", members.ToString())
            .Replace("{{Variables}}", variables.ToString())
            .Replace("{{H1}}", (676 + extra).ToString(CultureInfo.InvariantCulture))
            .Replace("{{H2}}", (636 + extra).ToString(CultureInfo.InvariantCulture)));

        var acts = plan.Acts;
                string Code(string text) => plan.Parameters.Any(p => string.Equals(p.Name, text, StringComparison.OrdinalIgnoreCase) && p.Type == ParamType.String)
                             ? $"[{text}]" : SecurityElement.Escape(text);

        

        void List(Action<int, string> line, string element, string? text)
        {
            line(4, $"<asa1:{element}>");
            line(6, "<scg:List x:TypeArguments=\"InArgument(x:String)\" Capacity=\"4\">");
            line(8, $"<InArgument x:TypeArguments=\"x:String\">{Code(text!)}</InArgument>");
            line(6, "</scg:List>");
            line(4, $"</asa1:{element}>");
        }

        void WriteIntersectionArguments(PointNode point, string[] slopeArguments, Action<int, string> line)
        {
            string type = point is AuxiliaryIntersectionNode auxiliary ? auxiliary.IntersectionType : ((IntersectionPointNode)point).IntersectionType;
            void StringArgument(string key, string? value) => line(6,
                $"<InArgument x:TypeArguments=\"x:String\" x:Key=\"{key}\">{SecurityElement.Escape(value ?? "")}</InArgument>");
            void NumberArgument(string key, string value) => line(6,
                $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"{key}\">{value}</InArgument>");
            void BooleanArgument(string key, bool value) => line(6,
                $"<InArgument x:TypeArguments=\"x:Boolean\" x:Key=\"{key}\">{value}</InArgument>");

            if (point is AuxiliaryIntersectionNode aux)
            {
                switch (type)
                {
                    case "Intersection: Two Links":
                        StringArgument("FirstLink1", aux.Link1); StringArgument("SecondLink1", aux.Link2);
                        BooleanArgument("ExtendFirstLink1", aux.ExtendLink1); BooleanArgument("ExtendSecondLink1", aux.ExtendLink2);
                        break;
                    case "Intersection: Link and Point Slope":
                        StringArgument("IntersectionLinkPointSlope_FirstLink", aux.Link);
                        StringArgument("IntersectionLinkPointSlope_Point", aux.Point);
                        BooleanArgument("IntersectionLinkPointSlope_ExtendFirstLink", aux.ExtendLink);
                        NumberArgument("Slope2", slopeArguments[0]);
                        BooleanArgument("IntersectionLinkPointSlope_ExtendSlope", aux.ExtendSlope);
                        BooleanArgument("IntersectionLinkPointSlope_ReverseSlope", aux.ReverseSlope);
                        break;
                    case "Intersection: Two Point Slopes":
                        StringArgument("IntersectionTwoPointsSlope_Point1", aux.Point1);
                        NumberArgument("IntersectionTwoPointsSlope_Slope1", slopeArguments[0]);
                        StringArgument("IntersectionTwoPointsSlope_Point2", aux.Point2);
                        NumberArgument("IntersectionTwoPointsSlope_Slope2", slopeArguments[1]);
                        BooleanArgument("IntersectionTwoPointsSlope_ExtendSlope1", aux.ExtendSlope1);
                        BooleanArgument("IntersectionTwoPointsSlope_ExtendSlope2", aux.ExtendSlope2);
                        BooleanArgument("IntersectionTwoPointsSlope_ReverseSlope1", aux.ReverseSlope1);
                        BooleanArgument("IntersectionTwoPointsSlope_ReverseSlope2", aux.ReverseSlope2);
                        break;
                }
            }
            else
            {
                var normal = (IntersectionPointNode)point;
                switch (type)
                {
                    case "Intersection: Two Links":
                        StringArgument("FirstLink1", normal.Link1); StringArgument("SecondLink1", normal.Link2);
                        BooleanArgument("ExtendFirstLink1", normal.ExtendLink1); BooleanArgument("ExtendSecondLink1", normal.ExtendLink2);
                        break;
                    case "Intersection: Link and Point Slope":
                        StringArgument("IntersectionLinkPointSlope_FirstLink", normal.Link);
                        StringArgument("IntersectionLinkPointSlope_Point", normal.Point);
                        BooleanArgument("IntersectionLinkPointSlope_ExtendFirstLink", normal.ExtendLink);
                        NumberArgument("Slope2", slopeArguments[0]);
                        BooleanArgument("IntersectionLinkPointSlope_ExtendSlope", normal.ExtendSlope);
                        BooleanArgument("IntersectionLinkPointSlope_ReverseSlope", normal.ReverseSlope);
                        break;
                    case "Intersection: Two Point Slopes":
                        StringArgument("IntersectionTwoPointsSlope_Point1", normal.Point1);
                        NumberArgument("IntersectionTwoPointsSlope_Slope1", slopeArguments[0]);
                        StringArgument("IntersectionTwoPointsSlope_Point2", normal.Point2);
                        NumberArgument("IntersectionTwoPointsSlope_Slope2", slopeArguments[1]);
                        BooleanArgument("IntersectionTwoPointsSlope_ExtendSlope1", normal.ExtendSlope1);
                        BooleanArgument("IntersectionTwoPointsSlope_ExtendSlope2", normal.ExtendSlope2);
                        BooleanArgument("IntersectionTwoPointsSlope_ReverseSlope1", normal.ReverseSlope1);
                        BooleanArgument("IntersectionTwoPointsSlope_ReverseSlope2", normal.ReverseSlope2);
                        break;
                }
            }
        }

        void Step(int i, int indent)
        {
            var act = acts[i];
            string pad = new(' ', indent);
            void Line(int extra2, string text) => sb.Append(pad).Append(' ', extra2).Append(text).Append(Nl);

            int x = 70 + 20 * i, y = 169 + 110 * i, nx = x + 20, ny = y + 110;

            int TargetIndex(string? target) => target == null ? -1 : acts.FindIndex(candidate =>
                string.Equals(candidate.Node.Id, target, StringComparison.OrdinalIgnoreCase));

            string TargetReference(string? target)
            {
                int targetIndex = TargetIndex(target);
                return targetIndex < 0 ? "<x:Null />" : $"<x:Reference>__ReferenceID{targetIndex}</x:Reference>";
            }

            if (act.Kind == Kind.Branch)
            {
                FlowEdges flow = plan.Edges[act.Node.Id];
                Line(0, $"<FlowDecision x:Name=\"__ReferenceID{i}\" Condition=\"{SecurityElement.Escape(act.Args[0])}\" DisplayName=\"{SecurityElement.Escape(act.Node.Id)}\">");
                Line(2, "<FlowDecision.True>");
                Line(4, TargetReference(flow.Then));
                Line(2, "</FlowDecision.True>");
                Line(2, "<FlowDecision.False>");
                Line(4, TargetReference(flow.Else));
                Line(2, "</FlowDecision.False>");
                Line(0, "</FlowDecision>");
                return;
            }

            Line(0, $"<FlowStep x:Name=\"__ReferenceID{i}\">");
            Line(2, "<sap:WorkflowViewStateService.ViewState>");
            Line(4, "<scg:Dictionary x:TypeArguments=\"x:String, x:Object\">");
            Line(6, $"<av:Point x:Key=\"ShapeLocation\">{x},{y}</av:Point>");
            Line(6, "<av:Size x:Key=\"ShapeSize\">200,22</av:Size>");
            if (plan.Edges[act.Node.Id].Next != null)
                Line(6, $"<av:PointCollection x:Key=\"ConnectorLocation\">{x + 100},{y + 22} {x + 100},{y + 52} {nx + 100},{y + 52} {nx + 100},{ny}</av:PointCollection>");
            Line(4, "</scg:Dictionary>");
            Line(2, "</sap:WorkflowViewStateService.ViewState>");

            void Expanded()
            {
                Line(4, "<sap:WorkflowViewStateService.ViewState>");
                Line(6, "<scg:Dictionary x:TypeArguments=\"x:String, x:Object\">");
                Line(8, "<x:Boolean x:Key=\"IsExpanded\">True</x:Boolean>");
                Line(6, "</scg:Dictionary>");
                Line(4, "</sap:WorkflowViewStateService.ViewState>");
            }

            const string Tail = "sap:VirtualizedContainerService.HintSize=\"200,22\"";
            string common = "ShowErrors=\"True\" SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\" SubassemblyRunMode=\"[SubassemblyRunMode]\"";

            switch (act.Kind)
            {
                case Kind.GetMarkPoint:
                    var markPoint = (GetMarkPointNode)act.Node;
                    Line(2, $"<asa1:GetMarkPointActivity ActivityId=\"{i + 1}\" DisplayName=\"{SecurityElement.Escape(act.Name)}\" Geometry=\"[Geometry]\" MarkName=\"{SecurityElement.Escape(markPoint.MarkName)}\" PointNumber=\"{SecurityElement.Escape(act.Name)}\" PrevFromPoint=\"{SecurityElement.Escape(markPoint.From ?? "Origin")}\" PrevOffset=\"{act.Args[0]}\" PrevDeltaElevation=\"{act.Args[1]}\" Side=\"[Side]\" ShowErrors=\"True\" {Tail} SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\" SubassemblyRunMode=\"[SubassemblyRunMode]\">" );
                    if (!string.IsNullOrWhiteSpace(markPoint.Code))
                        List((e, t) => Line(e, t), "GetMarkPointActivity.PointCodes", markPoint.Code);
                    Expanded();
                    Line(2, "</asa1:GetMarkPointActivity>");
                    break;

                case Kind.Point:
                    var p = (PointNode)act.Node;
                    string linkName = act.Name;
                    bool linked = linkName.Length > 0;
                    bool auxiliaryPoint = p is AuxiliaryPointNode;
                    bool autoCodes = linked && !auxiliaryPoint && p.LinkCode!.Length > 0;
                    bool pointCodes = !auxiliaryPoint && !string.IsNullOrEmpty(p.Code);
                    string geometry = p.GeometryType == "Delta X and Delta Y" && p.Slope != null ? "Slope and Delta X" : p.GeometryType;
                    bool slope = geometry.StartsWith("Slope", StringComparison.Ordinal);

                    var nulls = new List<string>();
                    if (!autoCodes) nulls.Add("AutoLinkCodes");
                    if (!linked) nulls.Add("AutoLinkGeometryName");
                    if (p.From == null) nulls.Add("FromPoint");
                    if (!pointCodes) nulls.Add("PointCodes");

                    var attrs = new List<string>();
                    attrs.AddRange(nulls.Select(n => $"{n}=\"{{x:Null}}\""));
                    attrs.Add($"ActivityId=\"{i + 1}\"");
                    attrs.Add("ApplyAOR=\"False\"");
                    attrs.Add($"AutoLink=\"{(linked ? "True" : "False")}\"");
                    if (linked) attrs.Add($"AutoLinkGeometryName=\"{linkName}\"");
                    string pointName = GraphEditor.PointOutputId(p);
                    attrs.Add($"DisplayName=\"{SecurityElement.Escape(linked ? $"{pointName}&{linkName}" : pointName)}\"");
                    if (p.From != null) attrs.Add($"FromPoint=\"{p.From}\"");
                    attrs.Add("Geometry=\"[Geometry]\"");
                    attrs.Add(Tail);
                    attrs.Add($"PointNumber=\"{p.Id}\"");
                    attrs.Add($"Positioning=\"{geometry switch
                    {
                        "Angle and Delta X" => "AngleAndDeltaX",
                        "Angle and Delta Y" => "AngleAndDeltaY",
                        "Angle and Distance" => "AngleAndDistance",
                        "Delta X on Surface" => "DeltaXOnSurface",
                        "Interpolate Point" => "InterpolatePoint",
                        "Slope and Delta X" => "SlopeAndDeltaX",
                        "Slope and Delta Y" => "SlopeAndDeltaY",
                        "Slope to Surface" => "SlopeToSurface",
                        _ => "DeltaXAndDeltaY"
                    }}\"");
                    attrs.Add("ShowErrors=\"True\"");
                    attrs.Add("Side=\"[Side]\"");
                    attrs.Add("SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\"");
                    attrs.Add("SubassemblyRunMode=\"[SubassemblyRunMode]\"");

                    string pointActivity = auxiliaryPoint ? "CreateAuxPoint" : "CreatePoint";
                    Line(2, $"<asa1:{pointActivity} " + string.Join(" ", attrs) + ">");
                    Line(4, $"<asa1:{pointActivity}.Arguments>");
                    if (geometry is "Slope and Delta X" or "Slope and Delta Y")
                    {
                        Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"Slope2\">{act.Args[0]}</InArgument>");
                        string key = geometry == "Slope and Delta Y" ? "DeltaY2" : "DeltaX2";
                        Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"{key}\">{act.Args[1]}</InArgument>");
                        //Line(6, "<x:Null x:Key=\"OffsetTarget2\" />");
                        //Line(6, "<InArgument x:TypeArguments=\"asw:ElevationTarget\" x:Key=\"ElevationTarget2\" />");
                        string? offsetTarget = IsSet(p.OffsetTarget) ? plan.Targets.First(t => string.Equals(t.Name, p.OffsetTarget, StringComparison.OrdinalIgnoreCase)).Name : null;
                        string? elevationTarget = IsSet(p.ElevationTarget) ? plan.Targets.First(t => string.Equals(t.Name, p.ElevationTarget, StringComparison.OrdinalIgnoreCase)).Name : null;
                        Line(6, offsetTarget == null ? "<x:Null x:Key=\"OffsetTarget2\" />"
                            : $"<InArgument x:TypeArguments=\"asw:OffsetTarget\" x:Key=\"OffsetTarget2\">[{offsetTarget}]</InArgument>");
                        Line(6, elevationTarget == null ? "<InArgument x:TypeArguments=\"asw:ElevationTarget\" x:Key=\"ElevationTarget2\" />"
                            : $"<InArgument x:TypeArguments=\"asw:ElevationTarget\" x:Key=\"ElevationTarget2\">[{elevationTarget}]</InArgument>");
                        Line(6, "<InArgument x:TypeArguments=\"asw:CrossSegmentType\" x:Key=\"Superelevation2\" />");
                    }
                    else if (geometry == "Delta X and Delta Y")
                    {
                        Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"DeltaX1\">{act.Args[0]}</InArgument>");
                        Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"DeltaY1\">{act.Args[1]}</InArgument>");
                    }
                    else if (geometry == "Delta X on Surface")
                    {
                        Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"DeltaX4\">{act.Args[0]}</InArgument>");
                        string pointSurfaceTarget = plan.Targets.First(target => string.Equals(target.Name, p.SurfaceTarget, StringComparison.OrdinalIgnoreCase)).Name;
                        Line(6, $"<InArgument x:TypeArguments=\"asw:SurfaceTarget\" x:Key=\"SurfaceTarget4\">[{pointSurfaceTarget}]</InArgument>");
                        Line(6, "<x:Null x:Key=\"OffsetTarget4\" />");
                    }
                    else if (geometry == "Slope to Surface")
                    {
                        Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"Slope3\">{act.Args[0]}</InArgument>");
                        Line(6, $"<InArgument x:TypeArguments=\"x:Boolean\" x:Key=\"ReverseSlopeDirection3\">{p.ReverseSlopeDirection}</InArgument>");
                        string slopeSurfaceTarget = plan.Targets.First(target => string.Equals(target.Name, p.SurfaceTarget, StringComparison.OrdinalIgnoreCase)).Name;
                        Line(6, $"<InArgument x:TypeArguments=\"asw:SurfaceTarget\" x:Key=\"SurfaceTarget3\">[{slopeSurfaceTarget}]</InArgument>");
                        Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"DeltaXForLayout3\">{act.Args[1]}</InArgument>");
                    }
                    else
                    {
                        string[] keys = geometry switch
                        {
                            "Angle and Delta X" => ["Angle1", "DeltaX1"],
                            "Angle and Delta Y" => ["Angle1", "DeltaY1"],
                            "Angle and Distance" => ["Angle1", "Distance1"],
                            "Interpolate Point" => ["ReferencePoint1"],
                            _ => ["DeltaX1", "DeltaY1"]
                        };
                        for (int a = 0; a < keys.Length && a < act.Args.Length; a++)
                            Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"{keys[a]}\">{act.Args[a]}</InArgument>");
                    }
                    Line(4, $"</asa1:{pointActivity}.Arguments>");
                    if (autoCodes) List((e, t) => Line(e, t), $"{pointActivity}.AutoLinkCodes", p.LinkCode);
                    if (pointCodes) List((e, t) => Line(e, t), $"{pointActivity}.PointCodes", p.Code);
                    Expanded();
                    Line(2, $"</asa1:{pointActivity}>");
                    break;

                case Kind.Link:
                    var link = (LinkNode)act.Node;
                    bool auxiliaryLink = link is AuxiliaryLinkNode;
                    string linkActivity = auxiliaryLink ? "CreateAuxLink" : "CreateLink";
                    Line(2, $"<asa1:{linkActivity} ActivityId=\"{i + 1}\" ApplyAOR=\"False\" DisplayName=\"{act.Name}\" EndPoint=\"{link.End}\" Geometry=\"[Geometry]\" {Tail} IsEnabled=\"True\" LinkNumber=\"{act.Name}\" ShowErrors=\"True\" StartPoint=\"{link.Start}\" SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\" SubassemblyRunMode=\"[SubassemblyRunMode]\">");
                    if (!auxiliaryLink && !string.IsNullOrWhiteSpace(link.Code))
                        List((e, t) => Line(e, t), "CreateLink.LinkCodes", link.Code);
                    Expanded();
                    Line(2, $"</asa1:{linkActivity}>");
                    break;

                case Kind.FilletArc:
                    var fillet = (FilletArcNode)act.Node;
                    string filletRoundBy = fillet.RoundBy switch
                    {
                        "By Radius" => "ByRadius",
                        "By Length" => "ByLength",
                        _ => throw new InvalidOperationException($"Unsupported fillet parameter type '{fillet.RoundBy}'.")
                    };
                    var filletAttrs = new List<string>
                    {
                        $"ActivityId=\"{i + 1}\"", $"DisplayName=\"{SecurityElement.Escape(act.Name)}\"",
                        "Geometry=\"[Geometry]\"", Tail, $"LinkNumber=\"{SecurityElement.Escape(act.Name)}\"",
                        $"FirstLink=\"{SecurityElement.Escape(fillet.FirstLink)}\"", $"SecondLink=\"{SecurityElement.Escape(fillet.SecondLink)}\"",
                        $"Tessellation=\"{act.Args[1]}\"", $"StartPointName=\"{SecurityElement.Escape(fillet.StartPointName)}\"",
                        $"EndPointName=\"{SecurityElement.Escape(fillet.EndPointName)}\"", "ShowErrors=\"True\"", "Side=\"[Side]\"",
                        "SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\"", "SubassemblyRunMode=\"[SubassemblyRunMode]\""
                    };
                    Line(2, "<asa1:FilletArcActivity " + string.Join(" ", filletAttrs) + ">");
                    Line(4, "<asa1:FilletArcActivity.Arguments>");
                    Line(6, $"<InArgument x:TypeArguments=\"asa1:RoundByEnum\" x:Key=\"RoundBy\">{filletRoundBy}</InArgument>");
                    Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"RoundParameter\">{act.Args[0]}</InArgument>");
                    Line(4, "</asa1:FilletArcActivity.Arguments>");
                    if (!string.IsNullOrWhiteSpace(fillet.Code)) List((e, t) => Line(e, t), "FilletArcActivity.LinkCodes", fillet.Code);
                    if (!string.IsNullOrWhiteSpace(fillet.StartPointCode)) List((e, t) => Line(e, t), "FilletArcActivity.StartPointCodes", fillet.StartPointCode);
                    if (!string.IsNullOrWhiteSpace(fillet.EndPointCode)) List((e, t) => Line(e, t), "FilletArcActivity.EndPointCodes", fillet.EndPointCode);
                    Expanded();
                    Line(2, "</asa1:FilletArcActivity>");
                    break;

                case Kind.OffsetGeometry:
                    var offsetGeometry = (OffsetGeometryNode)act.Node;
                    Line(2, $"<asa1:CreateOffset ActivityId=\"{i + 1}\" DisplayName=\"{SecurityElement.Escape(act.Name)}\" Geometry=\"[Geometry]\" {Tail} OffsetNumber=\"{SecurityElement.Escape(offsetGeometry.OffsetNumber)}\" Links=\"{SecurityElement.Escape(offsetGeometry.Links)}\" OffsetDistance=\"{act.Args[0]}\" ShowErrors=\"True\" SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\" SubassemblyRunMode=\"[SubassemblyRunMode]\">");
                    if (!string.IsNullOrWhiteSpace(offsetGeometry.OffsetCodes))
                        List((e, t) => Line(e, t), "CreateOffset.OffsetCodes", offsetGeometry.OffsetCodes);
                    Expanded();
                    Line(2, "</asa1:CreateOffset>");
                    break;

                case Kind.LoopGeometry:
                    var loopGeometry = (LoopGeometryNode)act.Node;
                    var loopAttrs = new List<string>
                    {
                        $"ActivityId=\"{i + 1}\"", $"DisplayName=\"{SecurityElement.Escape(act.Name)}\"",
                        "Geometry=\"[Geometry]\"", Tail, $"LoopNumber=\"{SecurityElement.Escape(loopGeometry.LoopNumber)}\"",
                        $"LoopDRepetition=\"{act.Args[0]}\"", $"Links=\"{SecurityElement.Escape(loopGeometry.Links)}\"",
                        "Side=\"[Side]\"", "ShowErrors=\"True\"", "SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\"",
                        "SubassemblyRunMode=\"[SubassemblyRunMode]\""
                    };
                    if (IsSet(loopGeometry.SurfaceTarget))
                        loopAttrs.Add($"SurfaceTarget=\"[{SecurityElement.Escape(loopGeometry.SurfaceTarget!)}]\"");
                    Line(2, "<asa1:CreateLoop " + string.Join(" ", loopAttrs) + " />");
                    break;

                case Kind.Intersection:
                    bool auxiliaryIntersection = act.Extra == "AuxIntersection";
                    string intersectionActivity = auxiliaryIntersection ? "AuxIntersection" : "LinkIntersection";
                    string intersectionType = act.Node is AuxiliaryIntersectionNode auxIntersection
                        ? auxIntersection.IntersectionType : ((IntersectionPointNode)act.Node).IntersectionType;
                    string sacIntersectionType = intersectionType switch
                    {
                        "Intersection: Two Links" => "IntersectionTwoLinks",
                        "Intersection: Link and Point Slope" => "IntersectionLinkPointSlope",
                        "Intersection: Two Point Slopes" => "IntersectionTwoPointsSlope",
                        _ => throw new InvalidOperationException($"Unsupported intersection type '{intersectionType}'.")
                    };
                    var intersectionAttrs = new List<string>
                    {
                        $"ActivityId=\"{i + 1}\"", "DisplayName=\"" + SecurityElement.Escape(act.Name) + "\"",
                        "Geometry=\"[Geometry]\"", Tail, $"CreationType=\"{sacIntersectionType}\"",
                        $"Index=\"[0]\"", $"PointNumber=\"{SecurityElement.Escape(act.Name)}\"",
                        "ShowErrors=\"True\"", "Side=\"[Side]\"", "SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\"",
                        "SubassemblyRunMode=\"[SubassemblyRunMode]\""
                    };
                    Line(2, $"<asa1:{intersectionActivity} " + string.Join(" ", intersectionAttrs) + ">");
                    Line(4, $"<asa1:{intersectionActivity}.Arguments>");
                    WriteIntersectionArguments((PointNode)act.Node, act.Args, (extra, text) => Line(extra, text));
                    Line(4, $"</asa1:{intersectionActivity}.Arguments>");
                    PointNode intersectionNode = (PointNode)act.Node;
                    if (!auxiliaryIntersection && !string.IsNullOrWhiteSpace(intersectionNode.Code))
                        List((e, t) => Line(e, t), $"{intersectionActivity}.PointCodes", intersectionNode.Code);
                    Expanded();
                    Line(2, $"</asa1:{intersectionActivity}>");
                    break;

                case Kind.SurfaceLink:
                    bool auxiliarySurface = act.Extra == "Aux";
                    string surfaceActivity = auxiliarySurface ? "StripSurfaceAuxActivity" : "StripSurfaceActivity";
                    string surfaceTarget;
                    string startPointName;
                    string endPointName;
                    string? startOffsetTarget;
                    string? endOffsetTarget;
                    string? linkCode = null;
                    string? startPointCode = null;
                    string? endPointCode = null;
                    if (act.Node is AuxiliarySurfaceLinkNode auxSurface)
                    {
                        surfaceTarget = auxSurface.SurfaceTarget;
                        startPointName = auxSurface.StartPointName;
                        endPointName = auxSurface.EndPointName;
                        startOffsetTarget = IsSet(auxSurface.StartOffsetTarget) ? auxSurface.StartOffsetTarget : null;
                        endOffsetTarget = IsSet(auxSurface.EndOffsetTarget) ? auxSurface.EndOffsetTarget : null;
                    }
                    else
                    {
                        var normalSurface = (SurfaceLinkNode)act.Node;
                        surfaceTarget = normalSurface.SurfaceTarget;
                        startPointName = normalSurface.StartPointName;
                        endPointName = normalSurface.EndPointName;
                        startOffsetTarget = IsSet(normalSurface.StartOffsetTarget) ? normalSurface.StartOffsetTarget : null;
                        endOffsetTarget = IsSet(normalSurface.EndOffsetTarget) ? normalSurface.EndOffsetTarget : null;
                        linkCode = normalSurface.Code;
                        startPointCode = normalSurface.StartPointCode;
                        endPointCode = normalSurface.EndPointCode;
                    }
                    var surfaceAttrs = new List<string>
                    {
                        $"ActivityId=\"{i + 1}\"", $"DisplayName=\"{SecurityElement.Escape(act.Name)}\"",
                        "Geometry=\"[Geometry]\"", Tail, $"LinkNumber=\"{SecurityElement.Escape(act.Name)}\"",
                        $"Surface=\"[{SecurityElement.Escape(surfaceTarget)}]\"",
                        $"StartOffset=\"{SecurityElement.Escape(act.Args[0])}\"", $"EndOffset=\"{SecurityElement.Escape(act.Args[1])}\"",
                        $"Depth=\"{SecurityElement.Escape(act.Args[2])}\"", $"DepthForLayoutMode=\"{SecurityElement.Escape(act.Args[3])}\"",
                        $"StartPointName=\"{SecurityElement.Escape(startPointName)}\"",
                        $"EndPointName=\"{SecurityElement.Escape(endPointName)}\"",
                        "ShowErrors=\"True\"", "Side=\"[Side]\"", "SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\"",
                        "SubassemblyRunMode=\"[SubassemblyRunMode]\""
                    };
                    if (startOffsetTarget != null) surfaceAttrs.Add($"StartOffsetTarget=\"[{SecurityElement.Escape(startOffsetTarget)}]\"");
                    if (endOffsetTarget != null) surfaceAttrs.Add($"EndOffsetTarget=\"[{SecurityElement.Escape(endOffsetTarget)}]\"");
                    Line(2, $"<asa1:{surfaceActivity} " + string.Join(" ", surfaceAttrs) + ">");
                    if (!auxiliarySurface)
                    {
                        if (!string.IsNullOrWhiteSpace(linkCode))
                            List((e, t) => Line(e, t), $"{surfaceActivity}.LinkCodes", linkCode);
                        if (!string.IsNullOrWhiteSpace(startPointCode))
                            List((e, t) => Line(e, t), $"{surfaceActivity}.StartPointCodes", startPointCode);
                        if (!string.IsNullOrWhiteSpace(endPointCode))
                            List((e, t) => Line(e, t), $"{surfaceActivity}.EndPointCodes", endPointCode);
                    }
                    Expanded();
                    Line(2, $"</asa1:{surfaceActivity}>");
                    break;

                case Kind.Curve:
                    bool auxiliaryCurve = act.Extra == "Aux";
                    string curveActivity = auxiliaryCurve ? "CreateAuxCurve" : "CreateCurve";
                    string curveType = act.Node is AuxiliaryCurveNode auxCurve ? auxCurve.CreationType : ((CurveNode)act.Node).CreationType;
                    string sacCurveType = curveType switch
                    {
                        "Arc: General" => "ArcGeneral",
                        "Arc: Three Points" => "Arc3Points",
                        "Parabola: General" => "ParabolaGeneral",
                        _ => throw new InvalidOperationException($"Unsupported curve type '{curveType}'.")
                    };
                    string curveStart = act.Node is AuxiliaryCurveNode acs ? acs.StartPoint : ((CurveNode)act.Node).StartPoint;
                    string curveEnd = act.Node is AuxiliaryCurveNode ace ? ace.EndPoint : ((CurveNode)act.Node).EndPoint;
                    string curveCenter = act.Node is AuxiliaryCurveNode acc ? acc.CenterPoint : ((CurveNode)act.Node).CenterPoint;
                    string curveArc = act.Node is AuxiliaryCurveNode aca ? aca.ArcPoint : ((CurveNode)act.Node).ArcPoint;
                    var curveAttrs = new List<string>
                    {
                        $"ActivityId=\"{i + 1}\"", $"DisplayName=\"{SecurityElement.Escape(act.Name)}\"",
                        "Geometry=\"[Geometry]\"", Tail, $"CreationType=\"{sacCurveType}\"",
                        $"StartPoint=\"{SecurityElement.Escape(curveStart)}\"", $"EndPoint=\"{SecurityElement.Escape(curveEnd)}\"",
                        $"NoIncrements=\"{SecurityElement.Escape(act.Args[0])}\"", $"LinkNumber=\"{SecurityElement.Escape(act.Name)}\"",
                        "ShowErrors=\"True\"", "Side=\"[Side]\"", "SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\"",
                        "SubassemblyRunMode=\"[SubassemblyRunMode]\""
                    };
                    Line(2, $"<asa1:{curveActivity} " + string.Join(" ", curveAttrs) + ">");
                    Line(4, $"<asa1:{curveActivity}.Arguments>");
                    if (curveType == "Arc: General")
                        Line(6, $"<InArgument x:TypeArguments=\"x:String\" x:Key=\"CenterPoint\">{SecurityElement.Escape(curveCenter)}</InArgument>");
                    else if (curveType == "Arc: Three Points")
                        Line(6, $"<InArgument x:TypeArguments=\"x:String\" x:Key=\"ArcPoint2\">{SecurityElement.Escape(curveArc)}</InArgument>");
                    else
                        Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"MidOrdinate\">{act.Args[1]}</InArgument>");
                    Line(4, $"</asa1:{curveActivity}.Arguments>");
                    if (!auxiliaryCurve && !string.IsNullOrWhiteSpace(((CurveNode)act.Node).Code))
                        List((e, t) => Line(e, t), $"{curveActivity}.LinkCodes", ((CurveNode)act.Node).Code);
                    Expanded();
                    Line(2, $"</asa1:{curveActivity}>");
                    break;

                case Kind.DaylightRounding:
                    var rounding = (DaylightRoundingNode)act.Node;
                    string roundOption = rounding.RoundOption switch
                    {
                        "Arc Rounding" => "ArcRounding",
                        "Parabolic Rounding" => "ParabolicRounding",
                        _ => throw new InvalidOperationException($"Unsupported daylight rounding option '{rounding.RoundOption}'.")
                    };
                    string roundBy = rounding.RoundBy switch
                    {
                        "By Radius" => "ByRadius",
                        "By Length" => "ByLength",
                        _ => throw new InvalidOperationException($"Unsupported daylight rounding parameter type '{rounding.RoundBy}'.")
                    };
                    var roundingAttrs = new List<string>
                    {
                        $"ActivityId=\"{i + 1}\"", $"DisplayName=\"{SecurityElement.Escape(act.Name)}\"",
                        "Geometry=\"[Geometry]\"", Tail,
                        $"DayLightLink=\"{SecurityElement.Escape(rounding.DaylightLink)}\"",
                        $"Surface=\"[{SecurityElement.Escape(rounding.SurfaceTarget)}]\"",
                        $"Tessellation=\"{SecurityElement.Escape(act.Args[1])}\"",
                        $"RoundOption=\"{roundOption}\"", $"LinkNumber=\"{SecurityElement.Escape(act.Name)}\"",
                        $"StartPointName=\"{SecurityElement.Escape(rounding.StartPointName)}\"",
                        $"EndPointName=\"{SecurityElement.Escape(rounding.EndPointName)}\"",
                        "ShowErrors=\"True\"", "Side=\"[Side]\"", "SubassemblyErrorCenter=\"[SubassemblyErrorCenter]\"",
                        "SubassemblyRunMode=\"[SubassemblyRunMode]\""
                    };
                    Line(2, "<asa1:RoundDayLightActivity " + string.Join(" ", roundingAttrs) + ">");
                    Line(4, "<asa1:RoundDayLightActivity.Arguments>");
                    Line(6, $"<InArgument x:TypeArguments=\"asa1:RoundByEnum\" x:Key=\"RoundBy\">{roundBy}</InArgument>");
                    Line(6, $"<InArgument x:TypeArguments=\"x:Double\" x:Key=\"RoundParameter\">{act.Args[0]}</InArgument>");
                    Line(4, "</asa1:RoundDayLightActivity.Arguments>");
                    if (!string.IsNullOrWhiteSpace(rounding.Code))
                        List((e, t) => Line(e, t), "RoundDayLightActivity.LinkCodes", rounding.Code);
                    if (!string.IsNullOrWhiteSpace(rounding.StartPointCode))
                        List((e, t) => Line(e, t), "RoundDayLightActivity.StartPointCodes", rounding.StartPointCode);
                    if (!string.IsNullOrWhiteSpace(rounding.EndPointCode))
                        List((e, t) => Line(e, t), "RoundDayLightActivity.EndPointCodes", rounding.EndPointCode);
                    Expanded();
                    Line(2, "</asa1:RoundDayLightActivity>");
                    break;

                case Kind.Shape:
                    var shape = (ShapeNode)act.Node;
                    Line(2, $"<asa1:CreateShape ActivityId=\"{i + 1}\" DisplayName=\"{act.Name}\" Geometry=\"[Geometry]\" {Tail} Links=\"{string.Join(",", act.Args)}\" ShapeNumber=\"{act.Name}\" {common}>");
                    Line(4, "<asa1:CreateShape.ComponentNames>");
                    foreach (string name in act.Args) Line(6, $"<x:String>{name}</x:String>");
                    Line(4, "</asa1:CreateShape.ComponentNames>");
                    if (shape.Code.Length > 0) List((e, t) => Line(e, t), "CreateShape.ShapeCodes", shape.Code);
                    Expanded();
                    Line(2, "</asa1:CreateShape>");
                    break;

                case Kind.Output:
                    var output = (OutputNode)act.Node;
                    var target = plan.Parameters.First(q => q.Name == output.Parameter);
                    string argType = target.Type switch { ParamType.Grade => "asw:Grade", ParamType.Integer => "x:Int32", _ => "x:Double" };
                    Line(2, $"<asa1:SetOutputParameterValue ActivityId=\"{i + 1}\" DisplayName=\"{SecurityElement.Escape($"{output.Parameter} = {output.Value.Trim()}")}\" {Tail} {common}>");
                    Line(4, "<asa1:SetOutputParameterValue.OutputParammeter>");
                    Line(6, $"<OutArgument x:TypeArguments=\"{argType}\">[{output.Parameter}]</OutArgument>");
                    Line(4, "</asa1:SetOutputParameterValue.OutputParammeter>");
                    Line(4, "<asa1:SetOutputParameterValue.Value>");
                    Line(6, $"<InArgument x:TypeArguments=\"x:Double\">{act.Args[0]}</InArgument>");
                    Line(4, "</asa1:SetOutputParameterValue.Value>");
                    Expanded();
                    Line(2, "</asa1:SetOutputParameterValue>");
                    break;
            }

            string? next = plan.Edges[act.Node.Id].Next;
            if (next != null)
            {
                Line(2, "<FlowStep.Next>");
                Line(4, TargetReference(next));
                Line(2, "</FlowStep.Next>");
            }
            Line(0, "</FlowStep>");
        }

        int startIndex = acts.FindIndex(act => string.Equals(act.Node.Id, plan.Entry, StringComparison.OrdinalIgnoreCase));
        if (startIndex < 0)
            sb.Append("      <x:Null />").Append(Nl);
        else
            sb.Append($"      <x:Reference>__ReferenceID{startIndex}</x:Reference>").Append(Nl);
        sb.Append("    </Flowchart.StartNode>").Append(Nl);
        sb.Append("    <Flowchart.Nodes>").Append(Nl);
        for (int i = 0; i < acts.Count; i++) Step(i, 6);
        sb.Append("    </Flowchart.Nodes>").Append(Nl);
        sb.Append(Template("xaml_footer.template"));
        return sb.ToString();
    }

    private static bool IsNumber(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v);

    private static string Template(string name)
    {
        using var stream = typeof(PktWriter).Assembly.GetManifestResourceStream("PktTemplate." + name)
                           ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        string text = reader.ReadToEnd();
        if (name == "xaml_header.template")
            return "\uFEFF" + text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        return text;
    }

    private static byte[] Bytes(string text) => new UTF8Encoding(false).GetBytes(text);

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex SafeName();
}