namespace SEdit.Core;

public sealed record Issue(string NodeId, string Field, string Message);

/// <summary>Static checks on top-level nodes: syntax, unknown names, dangling references.</summary>
public static class GraphValidator
{
    public static List<Issue> Validate(Graph graph)
    {
        var issues = new List<Issue>();
        graph = GraphEditor.EnsureGeneratedPointIds(graph);
        foreach (var group in GraphEditor.AllGroups(graph.Nodes))
            if (group.Nodes.Count > 0 && !group.Nodes.Any(n => string.Equals(n.Id, group.Entry, StringComparison.OrdinalIgnoreCase)))
                issues.Add(new Issue(group.Id, "Entry", $"entry '{group.Entry}' not found in the group"));
        graph = GraphEditor.Flatten(graph);
        var ids = graph.Nodes.Select(n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (graph.Nodes.Count > 0 && !ids.Contains(graph.Entry))
            issues.Add(new Issue(graph.Nodes[0].Id, "Entry", $"entry '{graph.Entry}' not found"));

        foreach (var dup in graph.Nodes.GroupBy(n => n.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            issues.Add(new Issue(dup.Key, "Id", "duplicate id"));

        var namedPoints = graph.Nodes.OfType<PointNode>()
            .SelectMany(point => new[]
            {
                (Name: GraphEditor.PointOutputId(point), NodeId: point.Id, Field: "PointId"),
                (Name: point.Id, NodeId: point.Id, Field: "Id")
            })
            .Concat(graph.Nodes.OfType<AuxiliarySurfaceLinkNode>().SelectMany(link => new[]
            {
                (Name: link.StartPointName, NodeId: link.Id, Field: "StartPointName"),
                (Name: link.EndPointName, NodeId: link.Id, Field: "EndPointName")
            }))
            .Concat(graph.Nodes.OfType<SurfaceLinkNode>().SelectMany(link => new[]
            {
                (Name: link.StartPointName, NodeId: link.Id, Field: "StartPointName"),
                (Name: link.EndPointName, NodeId: link.Id, Field: "EndPointName")
            }))
            .Concat(graph.Nodes.OfType<DaylightRoundingNode>().SelectMany(link => new[]
            {
                (Name: link.StartPointName, NodeId: link.Id, Field: "StartPointName"),
                (Name: link.EndPointName, NodeId: link.Id, Field: "EndPointName")
            }))
            .Concat(graph.Nodes.OfType<FilletArcNode>().SelectMany(link => new[]
            {
                (Name: link.StartPointName, NodeId: link.Id, Field: "StartPointName"),
                (Name: link.EndPointName, NodeId: link.Id, Field: "EndPointName")
            }))
            .Concat(graph.Nodes.OfType<OffsetGeometryNode>().SelectMany(link => new[]
            {
                (Name: link.StartPointName, NodeId: link.Id, Field: "StartPointName"),
                (Name: link.EndPointName, NodeId: link.Id, Field: "EndPointName")
            }))
            .Concat(graph.Nodes.OfType<LoopGeometryNode>().SelectMany(link => new[]
            {
                (Name: link.StartPointName, NodeId: link.Id, Field: "StartPointName"),
                (Name: link.EndPointName, NodeId: link.Id, Field: "EndPointName")
            }))
            .ToList();
        var points = namedPoints.Select(point => point.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var duplicate in namedPoints.Where(point => !string.IsNullOrWhiteSpace(point.Name))
                     .GroupBy(point => point.Name, StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Select(point => point.NodeId).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
            foreach (var point in duplicate.Where(point => point.Field != "Id"))
                issues.Add(new Issue(point.NodeId, point.Field, $"point name '{duplicate.Key}' is not unique"));
        foreach (var link in graph.Nodes.OfType<AuxiliarySurfaceLinkNode>())
        {
            string startName = link.StartPointName;
            string endName = link.EndPointName;
            if (string.IsNullOrWhiteSpace(startName)) issues.Add(new Issue(link.Id, "StartPointName", "point name is required"));
            if (string.IsNullOrWhiteSpace(endName)) issues.Add(new Issue(link.Id, "EndPointName", "point name is required"));
            if (!string.IsNullOrWhiteSpace(startName) && string.Equals(startName, endName, StringComparison.OrdinalIgnoreCase))
                issues.Add(new Issue(link.Id, "EndPointName", "start and end point names must be different"));
            if (string.Equals(startName, "Origin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(endName, "Origin", StringComparison.OrdinalIgnoreCase))
                issues.Add(new Issue(link.Id, "PointName", "point name 'Origin' is reserved"));
        }
        string[] generatedAuxiliaryLinkIds = GraphEditor.AuxiliaryLinkOutputs(graph)
            .Select(output => output.Id)
            .ToArray();
        var links = graph.Nodes.OfType<LinkNode>()
            .Where(n => n is not (SurfaceLinkNode or CurveNode or DaylightRoundingNode or FilletArcNode or OffsetGeometryNode or LoopGeometryNode))
            .Select(n => n.Id)
            .Concat(graph.Nodes.OfType<FilletArcNode>().Select(node => node.LinkId ?? node.Id))
            .Concat(graph.Nodes.OfType<OffsetGeometryNode>().SelectMany(node => GraphEditor.OffsetOutputLinkIds(graph, node)))
            .Concat(graph.Nodes.OfType<LoopGeometryNode>().Select(node => node.LinkId ?? node.Id))
            .Concat(graph.Nodes.OfType<DaylightRoundingNode>().Select(rounding => rounding.LinkId ?? rounding.Id))
            .Concat(graph.Nodes.OfType<SurfaceLinkNode>().Select(link => link.LinkId ?? link.Id))
            .Concat(graph.Nodes.OfType<CurveNode>().Select(curve => curve.LinkId ?? curve.Id))
            .Concat(graph.Nodes.OfType<PointNode>().Where(n => n.LinkCode != null)
                .SelectMany(point => new[] { point.Id, point.LinkId }
                    .Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id!)))
            .Concat(graph.Nodes.OfType<AuxiliaryPointNode>().Where(point => point.AddLink).Select(point => point.Id))
            .Concat(generatedAuxiliaryLinkIds)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var auxiliaryLinks = graph.Nodes.OfType<AuxiliaryLinkNode>().Select(link => link.Id)
            .Concat(graph.Nodes.OfType<AuxiliaryPointNode>().Where(point => point.AddLink).Select(point => point.Id))
            .Concat(generatedAuxiliaryLinkIds)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var duplicate in graph.Nodes.OfType<LinkNode>()
                     .Where(link => link is not (SurfaceLinkNode or CurveNode or DaylightRoundingNode or FilletArcNode or OffsetGeometryNode or LoopGeometryNode))
                     .Select(link => (Id: link.Id, NodeId: link.Id))
                     .Concat(graph.Nodes.OfType<FilletArcNode>().Select(node => (Id: node.LinkId ?? node.Id, NodeId: node.Id)))
                      .Concat(graph.Nodes.OfType<OffsetGeometryNode>().SelectMany(node => GraphEditor.OffsetOutputLinkIds(graph, node)
                          .Select(id => (Id: id, NodeId: node.Id))))
                     .Concat(graph.Nodes.OfType<LoopGeometryNode>().Select(node => (Id: node.LinkId ?? node.Id, NodeId: node.Id)))
                     .Concat(graph.Nodes.OfType<DaylightRoundingNode>().Select(rounding => (Id: rounding.LinkId ?? rounding.Id, NodeId: rounding.Id)))
                     .Concat(graph.Nodes.OfType<SurfaceLinkNode>().Select(link => (Id: link.LinkId ?? link.Id, NodeId: link.Id)))
                     .Concat(graph.Nodes.OfType<CurveNode>().Select(curve => (Id: curve.LinkId ?? curve.Id, NodeId: curve.Id)))
                     .Concat(graph.Nodes.OfType<PointNode>().Where(point => point.LinkCode != null && point.LinkId != null)
                         .Select(point => (Id: point.LinkId!, NodeId: point.Id)))
                      .Concat(graph.Nodes.OfType<AuxiliaryPointNode>().Where(point => point.AddLink)
                          .Select(point => (Id: point.Id, NodeId: point.Id)))
                     .GroupBy(link => link.Id, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            foreach (var link in duplicate)
                issues.Add(new Issue(link.NodeId, "LinkId", $"duplicate link id '{duplicate.Key}'"));

        foreach (var p in graph.Parameters)
            foreach (string message in GraphEditor.CheckParameter(p))
                issues.Add(new Issue("", $"parameter {p.Name}", message));
        foreach (var target in graph.TargetParameters)
        {
            foreach (string message in GraphEditor.CheckTargetParameter(target))
                issues.Add(new Issue("", $"target {target.Name}", message));
            if (!graph.Targets.Contains(target.Name, StringComparer.OrdinalIgnoreCase))
                issues.Add(new Issue("", $"target {target.Name}", "not listed as a graph target"));
            if (graph.Parameters.Any(parameter => string.Equals(parameter.Name, target.Name, StringComparison.OrdinalIgnoreCase)))
                issues.Add(new Issue("", $"target {target.Name}", "same name as a parameter"));
        }
        foreach (var dup in graph.TargetParameters.GroupBy(target => target.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            issues.Add(new Issue("", $"target {dup.Key}", "duplicate name"));
        foreach (var dup in graph.Parameters.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            issues.Add(new Issue("", $"parameter {dup.Key}", "duplicate name"));
        foreach (var group in graph.Parameters.SelectMany(p => p.Choices ?? new()).GroupBy(c => c.Name))
            if (group.Select(c => c.Value).Distinct().Count() > 1)
                issues.Add(new Issue("", $"choice {group.Key}", "same name with different values in different parameters"));
        foreach (var choice in graph.Parameters.SelectMany(p => p.Choices ?? new()).Where(c => graph.Parameters.Any(p => p.Name == c.Name)))
            issues.Add(new Issue("", $"choice {choice.Name}", "same name as a parameter"));

        foreach (var node in graph.Nodes)
        {
            foreach (var pin in GraphEditor.Pins(node))
            {
                string? target = GraphEditor.GetPin(node, pin);
                if (!string.IsNullOrEmpty(target) && !ids.Contains(target))
                    issues.Add(new Issue(node.Id, pin, $"'{target}' not found"));
            }

            if (node.DataInputPorts is { } inputPorts)
                foreach (string input in inputPorts.Keys.Where(input => node.DataInputs?.ContainsKey(input) != true))
                    issues.Add(new Issue(node.Id, input, "output port has no data input"));

            if (node is PointNode pointWithPorts && pointWithPorts.ValueInputPorts is { } valueInputPorts)
                foreach (string input in valueInputPorts.Keys.Where(input => pointWithPorts.ValueInputs?.ContainsKey(input) != true))
                    issues.Add(new Issue(node.Id, input, "output port has no value input"));

            foreach (var (input, sourceId, outputPort) in GraphEditor.DataInputEdges(node))
                {
                    DataType? expected = GraphEditor.InputType(node, input);
                    var source = graph.Nodes.FirstOrDefault(candidate => string.Equals(candidate.Id, sourceId, StringComparison.OrdinalIgnoreCase));
                    if (expected is null)
                        issues.Add(new Issue(node.Id, input, "not a data input"));
                    else if (source == null)
                        issues.Add(new Issue(node.Id, input, $"source node '{sourceId}' not found"));
                    else if (GraphEditor.OutputType(source, outputPort) != expected)
                        issues.Add(new Issue(node.Id, input, $"source '{sourceId}' must output {expected}"));
                    else if (GraphEditor.IsPointReferenceInput(node, input) && !GraphEditor.IsPointOutput(source, outputPort))
                        issues.Add(new Issue(node.Id, input, $"source '{sourceId}' must output a Point"));
                    else if (GraphEditor.IsLinkReferenceInput(node, input) && !GraphEditor.IsLinkOutput(source, outputPort))
                        issues.Add(new Issue(node.Id, input, $"source '{sourceId}' must output a Link"));
                    else if (source is LoopGeometryNode && outputPort == LoopGeometryNode.LinksOutputPin && !GraphEditor.IsMultiLinkInput(node, input))
                        issues.Add(new Issue(node.Id, input, "Loop Geometry Links output must connect to a multi-link input"));
                    else if (source is OffsetGeometryNode && outputPort == OffsetGeometryNode.LinksOutputPin && !GraphEditor.IsMultiLinkInput(node, input))
                        issues.Add(new Issue(node.Id, input, "Offset Geometry Links output must connect to a multi-link input"));
                    else if (GraphEditor.IsGeometryReferenceInput(node, input) &&
                             !GraphEditor.IsGeometryOutputAvailableBefore(graph, sourceId, outputPort, node.Id))
                        issues.Add(new Issue(node.Id, input, $"source '{sourceId}' is not available before this node on its execution path"));
                    else if (node is ShapeNode && input == "Links" && GraphEditor.IsAuxiliaryLinkOutput(source, outputPort))
                        issues.Add(new Issue(node.Id, input, $"auxiliary link '{sourceId}' cannot be used by a shape"));
                    else if (node is PropertyNode property && input == "Element" &&
                             !PropertyNode.PropertiesFor(source, outputPort).Contains(property.Property, StringComparer.Ordinal))
                        issues.Add(new Issue(node.Id, input, $"'{property.Property}' is not available from '{sourceId}'"));
                }

            switch (node)
            {
                case IntersectionPointNode intersection:
                    var intersectionLinks = GraphEditor.IntersectionLinkOptions(graph, node.Id)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    ValidateIntersection(intersection, intersection.IntersectionType, intersection.Link1, intersection.Link2,
                        intersection.ExtendLink1, intersection.ExtendLink2, intersection.Link, intersection.Point,
                        intersection.IntersectionSlope, intersection.ExtendLink, intersection.ExtendSlope, intersection.ReverseSlope,
                        intersection.Point1, intersection.Slope1, intersection.Point2, intersection.Slope2, intersectionLinks,
                        intersection.ExtendSlope1, intersection.ExtendSlope2, intersection.ReverseSlope1, intersection.ReverseSlope2);
                    break;
                case AuxiliaryMarkPointNode markPoint:
                    if (markPoint.DataInputs?.ContainsKey("From") != true) Ref(issues, node, "From", markPoint.From, points);
                    Expr(graph, issues, node, "DeltaX", markPoint.DeltaX);
                    Expr(graph, issues, node, "DeltaY", markPoint.DeltaY);
                    break;
                case GetMarkPointNode markPoint:
                    if (string.IsNullOrWhiteSpace(markPoint.MarkName)) issues.Add(new Issue(node.Id, "MarkName", "mark name is required"));
                    if (markPoint.DataInputs?.ContainsKey("From") != true) Ref(issues, node, "From", markPoint.From, points);
                    Expr(graph, issues, node, "Dx", markPoint.Dx);
                    Expr(graph, issues, node, "Dy", markPoint.Dy);
                    break;
                case FilletArcNode fillet:
                    var filletLinks = GraphEditor.IntersectionLinkOptions(graph, node.Id)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (fillet.DataInputs?.ContainsKey("FirstLink") != true) LinkRef(issues, node, "FirstLink", fillet.FirstLink, filletLinks);
                    if (fillet.DataInputs?.ContainsKey("SecondLink") != true) LinkRef(issues, node, "SecondLink", fillet.SecondLink, filletLinks);
                    if (!FilletArcNode.RoundByOptions.Contains(fillet.RoundBy, StringComparer.Ordinal))
                        issues.Add(new Issue(node.Id, "RoundBy", $"unknown rounding parameter type '{fillet.RoundBy}'"));
                    Expr(graph, issues, node, "Tessellation", fillet.Tessellation);
                    Expr(graph, issues, node, "RoundParameter", fillet.RoundParameter);
                    ValidateGeneratedEndpoints(node.Id, fillet.StartPointName, fillet.EndPointName, issues);
                    var filletChoices = GraphEditor.LinksBefore(graph, node.Id)
                        .ToDictionary(choice => choice.Id, StringComparer.OrdinalIgnoreCase);
                    if (fillet.DataInputs?.ContainsKey("FirstLink") != true && fillet.DataInputs?.ContainsKey("SecondLink") != true &&
                        filletChoices.TryGetValue(fillet.FirstLink, out var firstFilletLink) &&
                        filletChoices.TryGetValue(fillet.SecondLink, out var secondFilletLink) &&
                        !new[] { firstFilletLink.Start, firstFilletLink.End }.Intersect(
                            new[] { secondFilletLink.Start, secondFilletLink.End }, StringComparer.OrdinalIgnoreCase).Any())
                        issues.Add(new Issue(node.Id, "SecondLink", "First Link and Second Link must share an endpoint"));
                    break;
                case OffsetGeometryNode offset:
                    ValidateLinkList(graph, node, offset.Links,
                        GraphEditor.DataInputEdges(node).Any(edge => GraphEditor.IsMultiLinkInput(node, edge.Input)), issues);
                    Expr(graph, issues, node, "OffsetDistance", offset.OffsetDistance);
                    ValidateGeneratedEndpoints(node.Id, offset.StartPointName, offset.EndPointName, issues);
                    if (string.IsNullOrWhiteSpace(offset.OffsetNumber)) issues.Add(new Issue(node.Id, "OffsetNumber", "offset number is required"));
                    break;
                case LoopGeometryNode loopGeometry:
                    ValidateLinkList(graph, node, loopGeometry.Links,
                        GraphEditor.DataInputEdges(node).Any(edge => GraphEditor.IsMultiLinkInput(node, edge.Input)), issues);
                    Expr(graph, issues, node, "LoopRepetition", loopGeometry.LoopRepetition);
                    ValidateGeneratedEndpoints(node.Id, loopGeometry.StartPointName, loopGeometry.EndPointName, issues);
                    if (string.IsNullOrWhiteSpace(loopGeometry.LoopNumber)) issues.Add(new Issue(node.Id, "LoopNumber", "loop number is required"));
                    if (!string.IsNullOrWhiteSpace(loopGeometry.SurfaceTarget))
                        CheckTarget(loopGeometry, "SurfaceTarget", loopGeometry.SurfaceTarget, TargetParameterType.Surface);
                    break;
                case AuxiliaryIntersectionNode intersection:
                    var auxiliaryIntersectionLinks = GraphEditor.IntersectionLinkOptions(graph, node.Id)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (!AuxiliaryIntersectionNode.IntersectionTypes.Contains(intersection.IntersectionType, StringComparer.Ordinal))
                        issues.Add(new Issue(node.Id, "IntersectionType", $"unknown intersection type '{intersection.IntersectionType}'"));
                    switch (intersection.IntersectionType)
                    {
                        case "Intersection: Two Links":
                            if (intersection.DataInputs?.ContainsKey("Link1") != true) LinkRef(issues, node, "Link1", intersection.Link1, auxiliaryIntersectionLinks);
                            if (intersection.DataInputs?.ContainsKey("Link2") != true) LinkRef(issues, node, "Link2", intersection.Link2, auxiliaryIntersectionLinks);
                            break;
                        case "Intersection: Link and Point Slope":
                            if (intersection.DataInputs?.ContainsKey("Link") != true) LinkRef(issues, node, "Link", intersection.Link, auxiliaryIntersectionLinks);
                            if (intersection.DataInputs?.ContainsKey("Point") != true) Ref(issues, node, "Point", intersection.Point, points);
                            Expr(graph, issues, node, "Slope", intersection.IntersectionSlope);
                            break;
                        case "Intersection: Two Point Slopes":
                            if (intersection.DataInputs?.ContainsKey("Point1") != true) Ref(issues, node, "Point1", intersection.Point1, points);
                            if (intersection.DataInputs?.ContainsKey("Point2") != true) Ref(issues, node, "Point2", intersection.Point2, points);
                            Expr(graph, issues, node, "Slope1", intersection.Slope1);
                            Expr(graph, issues, node, "Slope2", intersection.Slope2);
                            break;
                    }
                    break;
                case AuxiliaryCurveNode curve:
                    if (!AuxiliaryCurveNode.CreationTypes.Contains(curve.CreationType, StringComparer.Ordinal))
                        issues.Add(new Issue(node.Id, "CreationType", $"unknown curve creation type '{curve.CreationType}'"));
                    if (curve.DataInputs?.ContainsKey("StartPoint") != true) Ref(issues, node, "StartPoint", curve.StartPoint, points, required: true);
                    if (curve.DataInputs?.ContainsKey("EndPoint") != true) Ref(issues, node, "EndPoint", curve.EndPoint, points, required: true);
                    if (curve.CreationType == "Arc: General" && curve.DataInputs?.ContainsKey("CenterPoint") != true) Ref(issues, node, "CenterPoint", curve.CenterPoint, points, required: true);
                    if (curve.CreationType == "Arc: Three Points" && curve.DataInputs?.ContainsKey("ArcPoint") != true) Ref(issues, node, "ArcPoint", curve.ArcPoint, points, required: true);
                    Expr(graph, issues, node, "ArcTessellation", curve.ArcTessellation);
                    if (curve.CreationType == "Parabola: General") Expr(graph, issues, node, "MidOrdinate", curve.MidOrdinate);
                    break;
                case DaylightRoundingNode rounding:
                    if (rounding.DataInputs?.ContainsKey("DaylightLink") != true)
                        LinkRef(issues, rounding, "DaylightLink", rounding.DaylightLink,
                            GraphEditor.IntersectionLinkOptions(graph, rounding.Id).ToHashSet(StringComparer.OrdinalIgnoreCase));
                    if (string.IsNullOrWhiteSpace(rounding.SurfaceTarget))
                        issues.Add(new Issue(rounding.Id, "SurfaceTarget", "surface target is required"));
                    CheckTarget(rounding, "SurfaceTarget", rounding.SurfaceTarget, TargetParameterType.Surface);
                    if (!DaylightRoundingNode.RoundOptions.Contains(rounding.RoundOption, StringComparer.Ordinal))
                        issues.Add(new Issue(rounding.Id, "RoundOption", $"unknown rounding option '{rounding.RoundOption}'"));
                    if (!DaylightRoundingNode.RoundByOptions.Contains(rounding.RoundBy, StringComparer.Ordinal))
                        issues.Add(new Issue(rounding.Id, "RoundBy", $"unknown rounding parameter type '{rounding.RoundBy}'"));
                    Expr(graph, issues, rounding, "RoundParameter", rounding.RoundParameter);
                    Expr(graph, issues, rounding, "Tessellation", rounding.Tessellation);
                    if (string.IsNullOrWhiteSpace(rounding.StartPointName)) issues.Add(new Issue(rounding.Id, "StartPointName", "point name is required"));
                    if (string.IsNullOrWhiteSpace(rounding.EndPointName)) issues.Add(new Issue(rounding.Id, "EndPointName", "point name is required"));
                    if (!string.IsNullOrWhiteSpace(rounding.StartPointName) &&
                        string.Equals(rounding.StartPointName, rounding.EndPointName, StringComparison.OrdinalIgnoreCase))
                        issues.Add(new Issue(rounding.Id, "EndPointName", "start and end point names must be different"));
                    if (string.Equals(rounding.StartPointName, "Origin", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(rounding.EndPointName, "Origin", StringComparison.OrdinalIgnoreCase))
                        issues.Add(new Issue(rounding.Id, "PointName", "point name 'Origin' is reserved"));
                    break;
                case AuxiliarySurfaceLinkNode surfaceLink:
                    if (string.IsNullOrWhiteSpace(surfaceLink.SurfaceTarget))
                        issues.Add(new Issue(node.Id, "SurfaceTarget", "surface target is required"));
                    CheckTarget(surfaceLink, "SurfaceTarget", surfaceLink.SurfaceTarget, TargetParameterType.Surface);
                    CheckTarget(surfaceLink, "StartOffsetTarget", surfaceLink.StartOffsetTarget, TargetParameterType.Offset);
                    CheckTarget(surfaceLink, "EndOffsetTarget", surfaceLink.EndOffsetTarget, TargetParameterType.Offset);
                    Expr(graph, issues, node, "StartX", surfaceLink.StartX);
                    Expr(graph, issues, node, "EndX", surfaceLink.EndX);
                    Expr(graph, issues, node, "Depth", surfaceLink.Depth);
                    Expr(graph, issues, node, "DepthForLayoutMode", surfaceLink.DepthForLayoutMode);
                    break;
                case CurveNode curve:
                    if (!AuxiliaryCurveNode.CreationTypes.Contains(curve.CreationType, StringComparer.Ordinal))
                        issues.Add(new Issue(node.Id, "CreationType", $"unknown curve creation type '{curve.CreationType}'"));
                    if (curve.DataInputs?.ContainsKey("StartPoint") != true) Ref(issues, node, "StartPoint", curve.StartPoint, points, required: true);
                    if (curve.DataInputs?.ContainsKey("EndPoint") != true) Ref(issues, node, "EndPoint", curve.EndPoint, points, required: true);
                    if (curve.CreationType == "Arc: General" && curve.DataInputs?.ContainsKey("CenterPoint") != true) Ref(issues, node, "CenterPoint", curve.CenterPoint, points, required: true);
                    if (curve.CreationType == "Arc: Three Points" && curve.DataInputs?.ContainsKey("ArcPoint") != true) Ref(issues, node, "ArcPoint", curve.ArcPoint, points, required: true);
                    Expr(graph, issues, node, "ArcTessellation", curve.ArcTessellation);
                    if (curve.CreationType == "Parabola: General") Expr(graph, issues, node, "MidOrdinate", curve.MidOrdinate);
                    break;
                case SurfaceLinkNode surfaceLink:
                    if (string.IsNullOrWhiteSpace(surfaceLink.SurfaceTarget))
                        issues.Add(new Issue(node.Id, "SurfaceTarget", "surface target is required"));
                    if (string.IsNullOrWhiteSpace(surfaceLink.StartPointName)) issues.Add(new Issue(node.Id, "StartPointName", "point name is required"));
                    if (string.IsNullOrWhiteSpace(surfaceLink.EndPointName)) issues.Add(new Issue(node.Id, "EndPointName", "point name is required"));
                    if (!string.IsNullOrWhiteSpace(surfaceLink.StartPointName) &&
                        string.Equals(surfaceLink.StartPointName, surfaceLink.EndPointName, StringComparison.OrdinalIgnoreCase))
                        issues.Add(new Issue(node.Id, "EndPointName", "start and end point names must be different"));
                    if (string.Equals(surfaceLink.StartPointName, "Origin", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(surfaceLink.EndPointName, "Origin", StringComparison.OrdinalIgnoreCase))
                        issues.Add(new Issue(node.Id, "PointName", "point name 'Origin' is reserved"));
                    CheckTarget(surfaceLink, "SurfaceTarget", surfaceLink.SurfaceTarget, TargetParameterType.Surface);
                    CheckTarget(surfaceLink, "StartOffsetTarget", surfaceLink.StartOffsetTarget, TargetParameterType.Offset);
                    CheckTarget(surfaceLink, "EndOffsetTarget", surfaceLink.EndOffsetTarget, TargetParameterType.Offset);
                    Expr(graph, issues, node, "StartX", surfaceLink.StartX);
                    Expr(graph, issues, node, "EndX", surfaceLink.EndX);
                    Expr(graph, issues, node, "Depth", surfaceLink.Depth);
                    Expr(graph, issues, node, "DepthForLayoutMode", surfaceLink.DepthForLayoutMode);
                    break;
                case PointNode p:
                    if (p.ValueInputs is { } valueInputs)
                        foreach (var (field, valueSourceId) in valueInputs)
                        {
                            if (!GraphEditor.NumericInputFields.Contains(field, StringComparer.Ordinal))
                                issues.Add(new Issue(node.Id, field, "not a numeric Point field"));
                            var source = graph.Nodes.FirstOrDefault(candidate => string.Equals(candidate.Id, valueSourceId, StringComparison.OrdinalIgnoreCase));
                            string? outputPort = p.ValueInputPorts?.GetValueOrDefault(field);
                            if (source == null)
                                issues.Add(new Issue(node.Id, field, $"source node '{valueSourceId}' not found"));
                            else if (GraphEditor.OutputType(source, outputPort) != DataType.Number)
                                issues.Add(new Issue(node.Id, field, $"source '{valueSourceId}' must output a number"));
                        }
                    foreach (var (field, value) in GraphEditor.Fields(p).Where(f =>
                                 (f.Name is "Dx" or "Dy" or "Slope" or "Angle" or "Distance") &&
                                 f.Value.Length > 0 && p.ValueInputs?.ContainsKey(f.Name) != true))
                        Expr(graph, issues, node, field, value);
                    foreach (var (field, targetName, expectedType) in new[]
                             {
                                 ("OffsetTarget", p.OffsetTarget, TargetParameterType.Offset),
                                 ("ElevationTarget", p.ElevationTarget, TargetParameterType.Elevation),
                                 ("SurfaceTarget", p.SurfaceTarget, TargetParameterType.Surface)
                             })
                    {
                        if (string.IsNullOrWhiteSpace(targetName)) continue;
                        if (!graph.Targets.Contains(targetName, StringComparer.OrdinalIgnoreCase))
                            issues.Add(new Issue(node.Id, field, $"target '{targetName}' not found"));
                        var definition = graph.TargetParameters.FirstOrDefault(target =>
                            string.Equals(target.Name, targetName, StringComparison.OrdinalIgnoreCase));
                        if (definition != null && definition.Type != expectedType)
                            issues.Add(new Issue(node.Id, field, $"target '{targetName}' has type {definition.Type}, expected {expectedType}"));
                    }
                    string geometry = p.GeometryType == "Delta X and Delta Y" && p.Slope != null
                        ? "Slope and Delta X"
                        : p.GeometryType;
                    if (p is AuxiliaryPointNode { AddLink: true, From: null })
                        issues.Add(new Issue(node.Id, "AddLink", "needs From"));
                    if (geometry is "Delta X on Surface" or "Slope to Surface" && string.IsNullOrWhiteSpace(p.SurfaceTarget))
                        issues.Add(new Issue(node.Id, "SurfaceTarget", $"{geometry} requires a surface target"));
                    if (p.DataInputs?.ContainsKey("From") != true) Ref(issues, node, "From", p.From, points);
                    if (p.DataInputs?.ContainsKey("ReferencePoint") != true) Ref(issues, node, "ReferencePoint", p.ReferencePoint, points);
                    if (p.DataInputs?.ContainsKey("DestinationPoint") != true) Ref(issues, node, "DestinationPoint", p.DestinationPoint, points);
                    if (p.InterpolateParameter != null) Expr(graph, issues, node, "InterpolateParameter", p.InterpolateParameter);
                    if (p.LinkCode != null && p.From == null && p.DataInputs?.ContainsKey("From") != true) issues.Add(new Issue(node.Id, "LinkCode", "needs From"));
                    break;
                case LinkNode l:
                    if (l.DataInputs?.ContainsKey("Start") != true) Ref(issues, node, "Start", l.Start, points, required: true);
                    if (l.DataInputs?.ContainsKey("End") != true) Ref(issues, node, "End", l.End, points, required: true);
                    break;
                case SetNode s:
                    if (s.Variable.Length == 0) issues.Add(new Issue(node.Id, "Variable", "name required"));
                    Expr(graph, issues, node, "Value", s.Value);
                    break;
                case BranchNode b:
                    if (b.DataInputs?.ContainsKey("Condition") != true) Expr(graph, issues, node, "Condition", b.Condition);
                    break;
                case LoopNode l:
                    Expr(graph, issues, node, "Count", l.Count);
                    if (string.IsNullOrEmpty(l.Body)) issues.Add(new Issue(node.Id, "body", "no body"));
                    break;
                case ShapeNode sh:
                    var shapeLinks = sh.Links.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    var shapeConnections = GraphEditor.DataInputEdges(sh)
                        .Where(edge => GraphEditor.IsMultiLinkInput(sh, edge.Input)).ToList();
                    bool hasConnectedLink = shapeConnections.Count > 0;
                    int totalLinks = shapeLinks.Length + shapeConnections.Sum(edge =>
                        graph.Nodes.FirstOrDefault(source => string.Equals(source.Id, edge.SourceId, StringComparison.OrdinalIgnoreCase)) is OffsetGeometryNode offset &&
                        edge.OutputPort == OffsetGeometryNode.LinksOutputPin
                            ? GraphEditor.OffsetOutputLinkIds(graph, offset).Count
                            : 1);
                    if (totalLinks is > 0 and < 2) issues.Add(new Issue(node.Id, "Links", "needs at least 2 links"));
                    foreach (string id in shapeLinks.Where(id => !links.Contains(id) && !id.Contains('.')))
                        issues.Add(new Issue(node.Id, "Links", $"link '{id}' not found"));
                    foreach (string id in shapeLinks.Where(auxiliaryLinks.Contains))
                        issues.Add(new Issue(node.Id, "Links", $"auxiliary link '{id}' cannot be used by a shape"));
                    if (totalLinks == 0) issues.Add(new Issue(node.Id, "Links", "no links selected"));
                    else if (!hasConnectedLink && shapeLinks.Length >= 2 && GraphEditor.ShapeProblem(graph, sh) is { } shapeProblem)
                        issues.Add(new Issue(node.Id, "Links", shapeProblem));
                    if (shapeLinks.Length > 0 && ids.Contains(node.Id))
                    {
                        var linksBefore = GraphEditor.LinkIdsBefore(graph, node.Id);
                        foreach (string id in shapeLinks.Where(id => links.Contains(id) && !linksBefore.Contains(id)))
                            issues.Add(new Issue(node.Id, "Links", $"link '{id}' is not created before this shape on its path (other branch, or after it)"));
                    }
                    break;
                case OutputNode o:
                    var target = graph.Parameters.FirstOrDefault(p => p.Name == o.Parameter);
                    if (target == null) issues.Add(new Issue(node.Id, "Parameter", $"parameter '{o.Parameter}' not found"));
                    else if (target.Direction != ParamDirection.Out) issues.Add(new Issue(node.Id, "Parameter", $"'{o.Parameter}' is not an Out parameter"));
                    Expr(graph, issues, node, "Value", o.Value);
                    break;
                case CallNode c:
                    if (!graph.Functions.ContainsKey(c.Function))
                        issues.Add(new Issue(node.Id, "Function", $"function '{c.Function}' not found"));
                    if (c.DataInputs?.ContainsKey("At") != true) Ref(issues, node, "At", c.At, points);
                    break;
                case PropertyNode property:
                    if (property.DataInputs?.GetValueOrDefault("Element") is not { } sourceId)
                        issues.Add(new Issue(node.Id, "Element", "required data input"));
                    else
                    {
                        var source = graph.Nodes.FirstOrDefault(candidate =>
                            string.Equals(candidate.Id, sourceId, StringComparison.OrdinalIgnoreCase));
                        string? outputPort = property.DataInputPorts?.GetValueOrDefault("Element");
                        if (source != null && !PropertyNode.PropertiesFor(source, outputPort).Contains(property.Property, StringComparer.Ordinal))
                            issues.Add(new Issue(node.Id, "Property", $"'{property.Property}' is not available on {source.GetType().Name.Replace("Node", "")}"));
                    }
                    if (property.Property is "DistanceTo" or "SlopeTo")
                    {
                        if (property.DataInputs?.GetValueOrDefault("OtherPoint") is not { } otherPointId)
                            issues.Add(new Issue(node.Id, "OtherPoint", "required data input"));
                        else if (graph.Nodes.FirstOrDefault(candidate =>
                                     string.Equals(candidate.Id, otherPointId, StringComparison.OrdinalIgnoreCase)) is not (PointNode or PropertyNode { Property: "StartPoint" or "EndPoint" }) ||
                                 property.DataInputPorts?.GetValueOrDefault("OtherPoint") == PointNode.LinkOutputPin)
                            issues.Add(new Issue(node.Id, "OtherPoint", "must be a Point node"));
                    }
                    if (property.Property == "HasIntersection")
                    {
                        if (property.DataInputs?.GetValueOrDefault("OtherLink") is not { } otherLinkId)
                            issues.Add(new Issue(node.Id, "OtherLink", "required data input"));
                        else if (graph.Nodes.FirstOrDefault(candidate =>
                                     string.Equals(candidate.Id, otherLinkId, StringComparison.OrdinalIgnoreCase)) is not LinkNode &&
                                 !(graph.Nodes.FirstOrDefault(candidate =>
                                       string.Equals(candidate.Id, otherLinkId, StringComparison.OrdinalIgnoreCase)) is PointNode pointLink &&
                                   property.DataInputPorts?.GetValueOrDefault("OtherLink") == PointNode.LinkOutputPin &&
                                   pointLink.LinkCode != null && pointLink.From != null))
                            issues.Add(new Issue(node.Id, "OtherLink", "must be a Link node"));
                    }
                    if ((property.Property is "MaxInterceptY" or "MinInterceptY") && property.DataInputs?.ContainsKey("Slope") != true)
                        Expr(graph, issues, node, "Slope", property.Slope);
                    break;
                case BaselineNode baseline:
                    if (baseline.Property is { } legacyProperty &&
                        !BaselineNode.Properties.Contains(legacyProperty, StringComparer.Ordinal))
                        issues.Add(new Issue(node.Id, "Property", $"unknown baseline property '{baseline.Property}'"));
                    break;
                case MathNode math:
                    if (!MathNode.Operations.Contains(math.Operation, StringComparer.Ordinal))
                        issues.Add(new Issue(node.Id, "Operation", $"unknown Math operation '{math.Operation}'"));
                    if (math.DataInputs?.ContainsKey("A") != true) Expr(graph, issues, node, "A", math.A);
                    if (math.DataInputs?.ContainsKey("B") != true) Expr(graph, issues, node, "B", math.B);
                    break;
                case LogicNode logic:
                    if (!LogicNode.Operations.Contains(logic.Operation, StringComparer.Ordinal))
                        issues.Add(new Issue(node.Id, "Operation", $"unknown Logic operation '{logic.Operation}'"));
                    if (logic.DataInputs?.ContainsKey("A") != true) Expr(graph, issues, node, "A", logic.A);
                    if (logic.Operation != "Not" && logic.DataInputs?.ContainsKey("B") != true)
                        Expr(graph, issues, node, "B", logic.B);
                    break;
            }
        }
        return issues;

        void ValidateIntersection(Node intersection, string type, string? link1, string? link2, bool extendLink1, bool extendLink2,
            string? link, string? point, string slope, bool extendLink, bool extendSlope, bool reverseSlope,
            string? point1, string slope1, string? point2, string slope2,
            HashSet<string> intersectionLinks,
            bool extendSlope1, bool extendSlope2, bool reverseSlope1, bool reverseSlope2)
        {
            if (!AuxiliaryIntersectionNode.IntersectionTypes.Contains(type, StringComparer.Ordinal))
                issues.Add(new Issue(intersection.Id, "IntersectionType", $"unknown intersection type '{type}'"));
            switch (type)
            {
                case "Intersection: Two Links":
                    if (intersection.DataInputs?.ContainsKey("Link1") != true) LinkRef(issues, intersection, "Link1", link1, intersectionLinks);
                    if (intersection.DataInputs?.ContainsKey("Link2") != true) LinkRef(issues, intersection, "Link2", link2, intersectionLinks);
                    break;
                case "Intersection: Link and Point Slope":
                    if (intersection.DataInputs?.ContainsKey("Link") != true) LinkRef(issues, intersection, "Link", link, intersectionLinks);
                    if (intersection.DataInputs?.ContainsKey("Point") != true) Ref(issues, intersection, "Point", point, points);
                    Expr(graph, issues, intersection, "Slope", slope);
                    break;
                case "Intersection: Two Point Slopes":
                    if (intersection.DataInputs?.ContainsKey("Point1") != true) Ref(issues, intersection, "Point1", point1, points);
                    if (intersection.DataInputs?.ContainsKey("Point2") != true) Ref(issues, intersection, "Point2", point2, points);
                    Expr(graph, issues, intersection, "Slope1", slope1);
                    Expr(graph, issues, intersection, "Slope2", slope2);
                    break;
            }
        }

        void CheckTarget(Node targetNode, string field, string? name, TargetParameterType expectedType)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!graph.Targets.Contains(name, StringComparer.OrdinalIgnoreCase))
                issues.Add(new Issue(targetNode.Id, field, $"target '{name}' not found"));
            var definition = graph.TargetParameters.FirstOrDefault(target =>
                string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase));
            if (definition != null && definition.Type != expectedType)
                issues.Add(new Issue(targetNode.Id, field, $"target '{name}' has type {definition.Type}, expected {expectedType}"));
        }

        void ValidateGeneratedEndpoints(string nodeId, string start, string end, List<Issue> currentIssues)
        {
            if (string.IsNullOrWhiteSpace(start)) currentIssues.Add(new Issue(nodeId, "StartPointName", "point name is required"));
            if (string.IsNullOrWhiteSpace(end)) currentIssues.Add(new Issue(nodeId, "EndPointName", "point name is required"));
            if (!string.IsNullOrWhiteSpace(start) && string.Equals(start, end, StringComparison.OrdinalIgnoreCase))
                currentIssues.Add(new Issue(nodeId, "EndPointName", "start and end point names must be different"));
            if (string.Equals(start, "Origin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(end, "Origin", StringComparison.OrdinalIgnoreCase))
                currentIssues.Add(new Issue(nodeId, "PointName", "point name 'Origin' is reserved"));
        }

        void ValidateLinkList(Graph currentGraph, Node currentNode, string values, bool hasConnectedLink, List<Issue> currentIssues)
        {
            string[] selected = values.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (selected.Length == 0 && !hasConnectedLink)
                currentIssues.Add(new Issue(currentNode.Id, "Links", "at least one link is required"));
            var available = GraphEditor.IntersectionLinkOptions(currentGraph, currentNode.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string link in selected)
                if (!available.Contains(link)) currentIssues.Add(new Issue(currentNode.Id, "Links", $"link '{link}' not found"));
        }
    }

    private static void LinkRef(List<Issue> issues, Node node, string field, string? value, HashSet<string> links)
    {
        if (string.IsNullOrWhiteSpace(value)) issues.Add(new Issue(node.Id, field, "link is required"));
        else if (!links.Contains(value)) issues.Add(new Issue(node.Id, field, $"link '{value}' not found"));
    }

    private static void Ref(List<Issue> issues, Node node, string field, string? value, HashSet<string> points, bool required = false)
    {
        if (string.IsNullOrEmpty(value))
        {
            if (required) issues.Add(new Issue(node.Id, field, "required"));
            return;
        }
        // "call.point" comes from a function; it is only known at run time.
        if (!string.Equals(value, "Origin", StringComparison.OrdinalIgnoreCase) && !points.Contains(value) && !value.Contains('.'))
            issues.Add(new Issue(node.Id, field, $"point '{value}' not found"));
    }

    private static void Expr(Graph graph, List<Issue> issues, Node node, string field, string text)
    {
        IReadOnlyList<string> names;
        try { names = Expression.NamesIn(text); }
        catch (FormatException ex) { issues.Add(new Issue(node.Id, field, ex.Message)); return; }

        foreach (string name in names.Distinct())
            if (!Known(graph, name)) issues.Add(new Issue(node.Id, field, $"unknown name '{name}'"));
    }

    private static bool Known(Graph graph, string name)
    {
        if (graph.Parameters.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Type != ParamType.String)) return true;
        if (graph.Parameters.Any(p => p.Choices?.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) == true)) return true;
        if (graph.Nodes.OfType<SetNode>().Any(s => string.Equals(s.Variable, name, StringComparison.OrdinalIgnoreCase))) return true;
        if (graph.Nodes.OfType<LoopNode>().Any(l => string.Equals(l.Index, name, StringComparison.OrdinalIgnoreCase))) return true;

        int dot = name.LastIndexOf('.');
        if (dot <= 0) return false;
        string owner = name[..dot], member = name[(dot + 1)..];

        if (graph.Targets.Contains(owner)) return member is "IsValid" or "Offset" or "Elevation";
        if (member is "X" or "Y")
        {
            if (graph.Nodes.OfType<PointNode>().Any(n =>
                    string.Equals(GraphEditor.PointOutputId(n), owner, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n.Id, owner, StringComparison.OrdinalIgnoreCase))) return true;
            int inner = owner.IndexOf('.');
            if (inner > 0) // call.point
            {
                var call = graph.Nodes.OfType<CallNode>().FirstOrDefault(c => c.Id == owner[..inner]);
                return call != null && graph.Functions.TryGetValue(call.Function, out var f)
                       && f.Nodes.OfType<PointNode>().Any(n => GraphEditor.PointOutputId(n) == owner[(inner + 1)..] ||
                                                               n.Id == owner[(inner + 1)..]);
            }
        }
        return false;
    }
}