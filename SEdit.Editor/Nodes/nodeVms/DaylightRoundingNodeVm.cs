using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class DaylightRoundingNodeVm : LinkNodeVm
{
    public override bool IsLinkChoice(string name) => name == "DaylightLink";
    public override bool IsTargetField(string name) => name == "SurfaceTarget";

    public override IReadOnlyList<string>? Choices(Node node, string name, Graph root) => name switch
    {
        "RoundOption" => DaylightRoundingNode.RoundOptions,
        "RoundBy" => DaylightRoundingNode.RoundByOptions,
        _ => null
    };
}
