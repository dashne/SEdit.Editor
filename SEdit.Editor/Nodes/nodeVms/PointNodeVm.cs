using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class PointNodeVm : NodeVm
{
    protected override IEnumerable<string> ValueInputs(Node node)
        => GraphEditor.NumericInputFields.Where(field => GraphEditor.Fields(node).Any(item => item.Name == field));

    protected override bool IsDataConnected(Node node, string slot)
        => ((PointNode)node).ValueInputs?.ContainsKey(slot) == true;

    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        var point = (PointNode)node;
        AddValueOutput(PointNode.PointOutputPin, $"Point [{GraphEditor.PointOutputId(point)}]", DataType.Element);
        if (GraphEditor.HasPointFrom(point) && (point.LinkCode != null || point is AuxiliaryPointNode { AddLink: true }))
            AddValueOutput(PointNode.LinkOutputPin, $"Link [{linkId(node)}]", DataType.Element);
    }
}