using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class LinkNodeVm : NodeVm
{
    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        AddValueOutput(PointNode.LinkOutputPin, $"Link [{linkId(node)}]", DataType.Element);
    }
}