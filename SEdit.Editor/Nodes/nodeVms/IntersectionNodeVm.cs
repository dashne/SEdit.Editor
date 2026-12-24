using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class IntersectionNodeVm : PointNodeVm
{
    // "From" is not listed here: it is a reference through IsPointReference.
    public override bool IsReference(Node node, string name) => base.IsReference(node, name) || IsLinkChoice(name);
    public override bool IsPointReference(string name) => name is "Point" or "Point1" or "Point2" || base.IsPointReference(name);
    public override bool IsLinkChoice(string name) => name is "Link1" or "Link2" or "Link";
    public override bool IsRefreshedLinkChoice(string name) => IsLinkChoice(name);
    public override bool IsBooleanField(string name) => base.IsBooleanField(name) ||
        name.StartsWith("Extend", StringComparison.Ordinal) || name is "ReverseSlope" or "ReverseSlope1" or "ReverseSlope2";

    public override IReadOnlyList<string>? Choices(Node node, string name, Graph root) => name == "IntersectionType"
        ? AuxiliaryIntersectionNode.IntersectionTypes
        : base.Choices(node, name, root);
}
