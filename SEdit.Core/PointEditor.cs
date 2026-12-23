using System.Globalization;

namespace SEdit.Core;

public sealed record MoveResult(Graph? Graph, bool MovedX, bool MovedY, string? Message);

/// <summary>Turns a dragged point back into graph edits. Only plain numbers are rewritten.</summary>
public static class PointEditor
{
    public static MoveResult Move(Graph graph, Result result, string pointName, double x, double y)
    {
        graph = GraphEditor.EnsureGeneratedPointIds(graph);
        //var node = graph.Nodes.OfType<PointNode>().FirstOrDefault(n => n.Id == pointName);
        var node = GraphEditor.AllNodes(graph.Nodes).OfType<PointNode>()
            .FirstOrDefault(n => GraphEditor.PointOutputId(n) == pointName || n.Id == pointName);
        if (node == null) return Fail("Not editable here (made by a loop or function).");
        if (result.Trace.Count(t => t.NodeId == node.Id) != 1) return Fail("Node runs more than once.");

        double fromX = 0, fromY = 0;
        if (node.From != null)
        {
            var from = result.Points.Concat(result.AuxiliaryPoints).FirstOrDefault(p => p.Name == node.From);
            if (from == null) return Fail($"Origin point '{node.From}' not found.");
            (fromX, fromY) = (from.X, from.Y);
        }

        var updated = node;
        bool movedX = false, movedY = false;

        if (IsNumber(node.Dx)) { updated = updated with { Dx = Format(x - fromX) }; movedX = true; }
        if (node.Slope == null && IsNumber(node.Dy)) { updated = updated with { Dy = Format(y - fromY) }; movedY = true; }

        if (!movedX && !movedY) return Fail("Dx and Dy are expressions; edit them in the graph.");

        string? note = movedX && movedY ? null : movedX ? "Y is locked (expression or slope)." : "X is locked (expression).";
        //return new MoveResult(graph with { Nodes = graph.Nodes.Select(n => n.Id == updated.Id ? updated : n).ToList() }, movedX, movedY, note);
        return new MoveResult(GraphEditor.ReplaceDeep(graph, updated), movedX, movedY, note);
    }

    private static MoveResult Fail(string message) => new(null, false, false, message);

    private static bool IsNumber(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static string Format(double value) =>
        Math.Round(value, 3).ToString("R", CultureInfo.InvariantCulture);
}