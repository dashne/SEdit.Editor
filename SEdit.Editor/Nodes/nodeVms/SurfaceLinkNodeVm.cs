using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class SurfaceLinkNodeVm : LinkNodeVm
{
    public override bool IsReference(Node node, string name) => GraphEditor.IsGeometryReferenceInput(node, name);
    public override bool IsTargetField(string name) => name is "SurfaceTarget" or "StartOffsetTarget" or "EndOffsetTarget";
}
