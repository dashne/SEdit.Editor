using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;


public sealed class LoopGeometryNodeVm : NodeVm
{
    protected override IEnumerable<string> InputSlots(Node node, string input)
        => input == "Links" ? GraphEditor.LinkInputSlots(node) : [input];

    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        AddValueOutput(LoopGeometryNode.LinksOutputPin, "Links", DataType.Element);
        AddValueOutput(LoopGeometryNode.LastPointOutputPin, "Last Point", DataType.Element);
    }
}
