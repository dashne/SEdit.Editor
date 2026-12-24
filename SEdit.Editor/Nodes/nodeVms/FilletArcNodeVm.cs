using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class FilletArcNodeVm : LinkNodeVm
{
    public override bool IsRefreshedLinkChoice(string name) => name is "FirstLink" or "SecondLink";

    public override IReadOnlyList<string>? Choices(Node node, string name, Graph root)
        => name == "RoundBy" ? FilletArcNode.RoundByOptions : null;
}
