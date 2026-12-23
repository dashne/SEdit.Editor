using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class BranchNodeVm : NodeVm
{
    protected override IEnumerable<string> ValueInputs(Node node) => ["Condition"];
}
