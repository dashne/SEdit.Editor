using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class CallNodeVm : NodeVm
{
    public override bool IsReference(Node node, string name) => base.IsReference(node, name) || IsPointOnlyReference(name);
    public override bool IsPointOnlyReference(string name) => name == "At";
}
