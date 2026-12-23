namespace SEdit.Core;

public enum SuggestionKind { Parameter, Choice, Variable, Point, Target, Function, Member, Keyword }

/// <summary>Replace Text[ReplaceStart .. ReplaceStart+ReplaceLength) with Insert.</summary>
public sealed record Suggestion(string Label, string Insert, SuggestionKind Kind, int ReplaceStart, int ReplaceLength);

public static class Completion
{
    private static readonly string[] Functions =
        { "abs", "sqrt", "round", "floor", "ceil", "sin", "cos", "tan", "atan", "min", "max" };

    private static readonly string[] TargetMembers = { "IsValid", "Offset", "Elevation" };
    private static readonly string[] PointMembers = { "X", "Y" };

    private static readonly HashSet<string> ExpressionFields =
        new()
        {
            "Dx", "Dy", "Slope", "Slope1", "Slope2", "Angle", "Distance", "OffsetTarget", "Value",
            "Condition", "Count", "A", "B", "DeltaX", "DeltaY", "Tessellation", "RoundParameter",
            "OffsetDistance", "LoopRepetition", "ArcTessellation", "MidOrdinate", "StartX", "EndX",
            "Depth", "DepthForLayoutMode", "InterpolateParameter"
        };
    private static readonly HashSet<string> PointFields = new() { "From", "ReferencePoint", "ReverseAngleReference", "Start", "End", "At" };

    /// <summary>Suggestions for the name being typed left of the caret. Empty prefix needs force (Ctrl+Space).</summary>
    public static IReadOnlyList<Suggestion> Suggest(Graph graph, string nodeId, string field, string text, int caret, bool force = false)
    {
        graph = GraphEditor.EnsureGeneratedPointIds(graph);
        bool expression = ExpressionFields.Contains(field);
        bool pointRef = PointFields.Contains(field);
        bool functionRef = field == "Function";
        Node? fieldNode = graph.Nodes.FirstOrDefault(n => string.Equals(n.Id, nodeId, StringComparison.OrdinalIgnoreCase));
        bool text_ = IsStringParameterField(fieldNode, field);
        bool outputRef = field == "Parameter";
        if (!expression && !pointRef && !functionRef && !text_ && !outputRef) return Array.Empty<Suggestion>();

        caret = Math.Clamp(caret, 0, text.Length);
        int start = caret;
        while (start > 0 && IsNameChar(text[start - 1])) start--;
        string token = text[start..caret];
        if (token.Length > 0 && char.IsAsciiDigit(token[0])) return Array.Empty<Suggestion>();
        if (token.Length == 0 && !force) return Array.Empty<Suggestion>();

        int dot = token.LastIndexOf('.');
        string owner = dot < 0 ? "" : token[..dot];
        string prefix = dot < 0 ? token : token[(dot + 1)..];
        int replaceStart = start + (dot < 0 ? 0 : dot + 1);

        var candidates = new List<(string Label, string Insert, SuggestionKind Kind)>();

        if (functionRef)
            candidates.AddRange(graph.Functions.Keys.Select(k => (k, k, SuggestionKind.Function)));
        else if (text_)
        {
            if (dot >= 0) return Array.Empty<Suggestion>();
            candidates.AddRange(graph.Parameters.Where(p => p.Type == ParamType.String).Select(p => (p.Name, p.Name, SuggestionKind.Parameter)));
        }
        else if (outputRef)
        {
            if (dot >= 0) return Array.Empty<Suggestion>();
            candidates.AddRange(graph.Parameters.Where(p => p.Direction == ParamDirection.Out).Select(p => (p.Name, p.Name, SuggestionKind.Parameter)));
        }
        else if (dot >= 0)
        {
            if (!expression && !pointRef) return Array.Empty<Suggestion>();
            foreach (var member in MembersOf(graph, owner, expression))
                candidates.Add((member.Label, member.Label, member.Kind));
        }
        else
        {
            var points = GraphEditor.PreviousNodes(graph, nodeId).OfType<PointNode>().Select(GraphEditor.PointOutputId);
            candidates.AddRange(points.Select(id => (id, id, SuggestionKind.Point)));
            candidates.AddRange(graph.Nodes.OfType<CallNode>().Select(c => (c.Id, c.Id, SuggestionKind.Point)));

            if (expression)
            {
                candidates.AddRange(graph.Parameters.Where(p => p.Type != ParamType.String).Select(p => (p.Name, p.Name, SuggestionKind.Parameter)));
                candidates.AddRange(graph.Parameters.SelectMany(p => p.Choices ?? new()).Select(c => (c.Name, c.Name, SuggestionKind.Choice)));
                candidates.AddRange(graph.Nodes.OfType<SetNode>().Select(s => s.Variable).Distinct()
                    .Select(v => (v, v, SuggestionKind.Variable)));
                candidates.AddRange(graph.Nodes.OfType<LoopNode>().Select(l => l.Index).Distinct()
                    .Select(v => (v, v, SuggestionKind.Variable)));
                candidates.AddRange(graph.Targets.Select(t => (t, t, SuggestionKind.Target)));
                candidates.AddRange(Functions.Select(f => (f, f + "(", SuggestionKind.Function)));
                candidates.Add(("true", "true", SuggestionKind.Keyword));
                candidates.Add(("false", "false", SuggestionKind.Keyword));
            }
        }

        return candidates
            .Where(c => c.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && c.Label != prefix)
            .DistinctBy(c => c.Label)
            .OrderBy(c => c.Kind).ThenBy(c => c.Label, StringComparer.OrdinalIgnoreCase)
            .Select(c => new Suggestion(c.Label, c.Insert, c.Kind, replaceStart, caret - replaceStart))
            .ToList();
    }

    private static bool IsStringParameterField(Node? node, string field)
    {
        if (node == null) return false;
        return field switch
        {
            "Code" => node is PointNode && node is not AuxiliaryPointNode ||
                node is LinkNode || node is ShapeNode || node is CurveNode || node is SurfaceLinkNode ||
                node is FilletArcNode || node is DaylightRoundingNode,
            "LinkCode" => node is PointNode && node is not AuxiliaryPointNode,
            "StartPointCode" or "EndPointCode" => node is FilletArcNode || node is DaylightRoundingNode || node is SurfaceLinkNode,
            "PointCode" => node is CurveNode || node is AuxiliaryCurveNode,
            _ => false
        };
    }

    private static IEnumerable<(string Label, SuggestionKind Kind)> MembersOf(Graph graph, string owner, bool expression)
    {
        if (graph.Targets.Contains(owner))
            return expression ? TargetMembers.Select(m => (m, SuggestionKind.Member)) : Enumerable.Empty<(string, SuggestionKind)>();

        if (graph.Nodes.OfType<PointNode>().Any(n => string.Equals(GraphEditor.PointOutputId(n), owner, StringComparison.OrdinalIgnoreCase) ||
                                                     string.Equals(n.Id, owner, StringComparison.OrdinalIgnoreCase)))
            return expression ? PointMembers.Select(m => (m, SuggestionKind.Member)) : Enumerable.Empty<(string, SuggestionKind)>();

        var call = graph.Nodes.OfType<CallNode>().FirstOrDefault(c => c.Id == owner);
        if (call != null && graph.Functions.TryGetValue(call.Function, out var function))
            return function.Nodes.OfType<PointNode>().Select(n => (n.Id, SuggestionKind.Point));

        // "call.point" has X and Y.
        int dot = owner.IndexOf('.');
        if (dot > 0 && expression)
        {
            var outer = graph.Nodes.OfType<CallNode>().FirstOrDefault(c => c.Id == owner[..dot]);
            if (outer != null && graph.Functions.TryGetValue(outer.Function, out var f)
                && f.Nodes.OfType<PointNode>().Any(n => GraphEditor.PointOutputId(n) == owner[(dot + 1)..] || n.Id == owner[(dot + 1)..]))
                return PointMembers.Select(m => (m, SuggestionKind.Member));
        }
        return Enumerable.Empty<(string, SuggestionKind)>();
    }

    private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '.';
}