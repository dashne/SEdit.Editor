using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class CantNodeVm : NodeVm
{
    protected override bool HasExecInput => false;

    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        foreach (var (property, type) in CantNode.OutputProperties)
            AddValueOutput(CantNode.OutputPin(property), property, type);
    }
}