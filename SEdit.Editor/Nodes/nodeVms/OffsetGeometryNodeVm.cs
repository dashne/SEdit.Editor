using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class OffsetGeometryNodeVm : LinkListNodeVm
{
    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        AddValueOutput(OffsetGeometryNode.LinksOutputPin, "Links", DataType.Element);
    }

    public override string? LinksValue(Node node) => ((OffsetGeometryNode)node).Links;
}
