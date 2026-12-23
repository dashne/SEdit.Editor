using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class BaselineNodeVm : NodeVm
{
    protected override bool HasExecInput => false;

    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        foreach (string property in BaselineNode.Properties)
            AddValueOutput(BaselineNode.OutputPin(property), property, DataType.Number);
        if (((BaselineNode)node).Property is { } legacy)
            AddValueOutput("data:Value", legacy, DataType.Number);
    }
}