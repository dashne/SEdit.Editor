using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

internal static class NodeVmFactory
{
    public static NodeVm Create(Node node, string title, string summary, bool isEntry, string error)
    {
        NodeVm vm = node switch
        {
            AuxiliaryIntersectionNode => new AuxiliaryIntersectionNodeVm(),
            AuxiliaryMarkPointNode => new AuxiliaryMarkPointNodeVm(),
            AuxiliaryPointNode => new AuxiliaryPointNodeVm(),
            IntersectionPointNode => new IntersectionPointNodeVm(),
            GetMarkPointNode => new GetMarkPointNodeVm(),
            PointNode => new PointNodeVm(),
            AuxiliaryCurveNode => new AuxiliaryCurveNodeVm(),
            AuxiliarySurfaceLinkNode => new AuxiliarySurfaceLinkNodeVm(),
            AuxiliaryLinkNode => new AuxiliaryLinkNodeVm(),
            SurfaceLinkNode => new SurfaceLinkNodeVm(),
            CurveNode => new CurveNodeVm(),
            DaylightRoundingNode => new DaylightRoundingNodeVm(),
            FilletArcNode => new FilletArcNodeVm(),
            OffsetGeometryNode => new OffsetGeometryNodeVm(),
            LoopGeometryNode => new LoopGeometryNodeVm(),
            LinkNode => new LinkNodeVm(),
            LayoutModeNode => new LayoutModeNodeVm(),
            BaselineNode => new BaselineNodeVm(),
            SENode => new SENodeVm(),
            CantNode => new CantNodeVm(),
            SetNode => new SetNodeVm(),
            BranchNode => new BranchNodeVm(),
            LoopNode => new LoopNodeVm(),
            CallNode => new CallNodeVm(),
            ShapeNode => new ShapeNodeVm(),
            OutputNode => new OutputNodeVm(),
            PropertyNode => new PropertyNodeVm(),
            MathNode => new MathNodeVm(),
            LogicNode => new LogicNodeVm(),
            GroupNode => new GroupNodeVm(),
            _ => throw new NotSupportedException($"No node view model is registered for {node.GetType().Name}.")
        };

        vm.Id = node.Id;
        vm.Title = title;
        vm.Summary = summary;
        vm.IsEntry = isEntry;
        vm.IsShape = node is ShapeNode;
        vm.IsGroup = node is GroupNode;
        vm.Error = error;
        return vm;
    }
}
