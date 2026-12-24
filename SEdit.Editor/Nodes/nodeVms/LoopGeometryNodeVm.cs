using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class LoopGeometryNodeVm : LinkListNodeVm
{
    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        AddValueOutput(LoopGeometryNode.LinksOutputPin, "Links", DataType.Element);
        AddValueOutput(LoopGeometryNode.LastPointOutputPin, "Last Point", DataType.Element);
    }

    public override bool IsTargetField(string name) => name == "SurfaceTarget";
    public override string? LinksValue(Node node) => ((LoopGeometryNode)node).Links;
}
