using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public class PointNodeVm : NodeVm
{
    protected override IEnumerable<string> ValueInputs(Node node)
        => GraphEditor.NumericInputFields.Where(field => GraphEditor.Fields(node).Any(item => item.Name == field));

    protected override bool IsDataConnected(Node node, string slot)
        => ((PointNode)node).ValueInputs?.ContainsKey(slot) == true;

    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        var point = (PointNode)node;
        AddValueOutput(PointNode.PointOutputPin, $"Point [{GraphEditor.PointOutputId(point)}]", DataType.Element);
        if (GraphEditor.HasPointFrom(point) && (point.LinkCode != null || point is AuxiliaryPointNode { AddLink: true }))
            AddValueOutput(PointNode.LinkOutputPin, $"Link [{linkId(node)}]", DataType.Element);
    }

    public override bool IsReference(Node node, string name) => base.IsReference(node, name) || name == "From" || IsPointReference(name);
    public override bool IsPointReference(string name) => name is "From" or "ReferencePoint" or "DestinationPoint";
    public override bool IsTargetField(string name) => name is "SurfaceTarget" or "OffsetTarget" or "ElevationTarget";
    public override bool IsBooleanField(string name) => name is "ReverseAngleReference" or "ReverseSlopeDirection";
    public override bool IsLinkCodeField(Node node, string name) => name == "LinkCode" || node is AuxiliaryPointNode && name == "AddLink";
    public override bool IsLinkEnabled(Node node) => node is AuxiliaryPointNode auxiliary ? auxiliary.AddLink : ((PointNode)node).LinkCode != null;

    public override string? FieldLabel(string name) => name switch
    {
        "OffsetTarget" => "Offset",
        "ElevationTarget" => "Elev.",
        "Superelevation" => "Super",
        _ => null
    };

    public override IReadOnlyList<string>? Choices(Node node, string name, Graph root) => name switch
    {
        "GeometryType" => PointNode.GeometryTypes.ToList(),
        "Superelevation" => PointNode.SuperelevationTypes.ToList(),
        _ => null
    };

    public override bool IsInputConnected(Node node, string name)
        => ((PointNode)node).ValueInputs?.ContainsKey(name) == true || base.IsInputConnected(node, name);

    public override Graph SetLinkEnabled(Graph graph, Node node, bool enabled) => node is AuxiliaryPointNode
        ? GraphEditor.SetField(graph, node.Id, "AddLink", enabled.ToString())
        : base.SetLinkEnabled(graph, node, enabled);
}
