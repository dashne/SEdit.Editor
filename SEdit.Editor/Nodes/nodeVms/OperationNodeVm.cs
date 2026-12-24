using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class OperationNodeVm : NodeVm
{
    protected override bool HasExecInput => false;

    protected override IEnumerable<string> ValueInputs(Node node)
        => node is LogicNode { Operation: "Not" } ? ["A"] : ["A", "B"];

    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        AddValueOutput("data:Value", "Value", GraphEditor.OutputType(node)!.Value);
    }

    public override IReadOnlyList<string>? Choices(Node node, string name, Graph root) => name != "Operation" ? null
        : node is MathNode ? MathNode.Operations.ToList() : LogicNode.Operations.ToList();
}
