using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class SENodeVm : NodeVm
{
    protected override bool HasExecInput => false;

    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        foreach (var (property, type) in SENode.OutputProperties)
            AddValueOutput(SENode.OutputPin(property), property, type);
    }
}