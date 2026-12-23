using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class SetNodeVm : NodeVm
{
    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        AddValueOutput("value", $"Value: {((SetNode)node).Variable}", DataType.Number);
    }
}