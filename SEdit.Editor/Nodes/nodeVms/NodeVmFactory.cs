using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

internal static class NodeVmFactory
{
    public static string Title(Node node)
    {
        if (node is GroupNode group) return string.IsNullOrWhiteSpace(group.Title) ? "Group" : group.Title;
        string name = node switch
        {
            DaylightRoundingNode => "Daylight Rounding",
            IntersectionPointNode => "Intersection Point",
            GetMarkPointNode => "Get Mark Point",
            FilletArcNode => "Fillet Arc",
            OffsetGeometryNode => "Offset Geometry",
            LoopGeometryNode => "Loop Geometry",
            SurfaceLinkNode => "Surface Link",
            AuxiliaryCurveNode => "Auxiliary Curve",
            AuxiliarySurfaceLinkNode => "Auxiliary Surface Link",
            AuxiliaryIntersectionNode => "Auxiliary Intersection",
            AuxiliaryMarkPointNode => "Auxiliary Mark Point",
            LayoutModeNode => "Layout mode",
            AuxiliaryPointNode => "Auxiliary Point",
            AuxiliaryLinkNode => "Auxiliary Link",
            _ => node.GetType().Name.Replace("Node", "")
        };
        return $"{name}  {node.Id}";
    }

    public static NodeVm Create(Node node, string title, string summary, bool isEntry, string error)
    {
        NodeVm vm = node switch
        {
            IntersectionPointNode or AuxiliaryIntersectionNode => new IntersectionNodeVm(),
            PointNode => new PointNodeVm(),
            AuxiliaryCurveNode or CurveNode => new CurveNodeVm(),
            AuxiliarySurfaceLinkNode or SurfaceLinkNode => new SurfaceLinkNodeVm(),
            DaylightRoundingNode => new DaylightRoundingNodeVm(),
            FilletArcNode => new FilletArcNodeVm(),
            OffsetGeometryNode => new OffsetGeometryNodeVm(),
            LoopGeometryNode => new LoopGeometryNodeVm(),
            LinkNode => new LinkNodeVm(),
            ShapeNode => new ShapeNodeVm(),
            CallNode => new CallNodeVm(),
            BranchNode => new BranchNodeVm(),
            LayoutModeNode => new LayoutModeNodeVm(),
            SetNode => new SetNodeVm(),
            PropertyNode => new PropertyNodeVm(),
            BaselineNode => new BaselineNodeVm(),
            SENode => new SENodeVm(),
            CantNode => new CantNodeVm(),
            MathNode or LogicNode => new OperationNodeVm(),
            _ => new NodeVm()
        };

        vm.NodeType = node.GetType().Name;
        vm.Id = node.Id;
        vm.Title = title;
        vm.Summary = summary;
        vm.IsEntry = isEntry;
        vm.IsGroup = node is GroupNode;
        vm.Error = error;
        return vm;
    }
}
