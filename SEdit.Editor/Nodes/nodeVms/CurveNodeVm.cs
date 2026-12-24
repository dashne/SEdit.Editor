using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class CurveNodeVm : LinkNodeVm
{
    public override bool IsReference(Node node, string name)
        => GraphEditor.IsGeometryReferenceInput(node, name) || IsPointReference(name);
    public override bool IsPointReference(string name) => name is "StartPoint" or "CenterPoint" or "ArcPoint" or "EndPoint";

    public override IReadOnlyList<string>? Choices(Node node, string name, Graph root)
        => name == "CreationType" ? AuxiliaryCurveNode.CreationTypes : null;
}
