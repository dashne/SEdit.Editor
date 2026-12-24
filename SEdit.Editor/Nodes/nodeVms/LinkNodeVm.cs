using SEdit.Core;
using SEdit.Editor.Nodes.nodeVms;

namespace SEdit.Editor.Nodes.nodeVms;

public class LinkNodeVm : NodeVm
{
    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        AddValueOutput(PointNode.LinkOutputPin, $"Link [{linkId(node)}]", DataType.Element);
    }

    public override bool IsReference(Node node, string name) => base.IsReference(node, name) || name is "Start" or "End";
    public override bool IsOriginReference(string name) => name is "Start" or "End" || base.IsOriginReference(name);
}
