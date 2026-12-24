using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class PropertyNodeVm : NodeVm
{
    protected override bool HasExecInput => false;
    protected override bool ShowsDataPorts => true;

    protected override IEnumerable<string> ValueInputs(Node node) => ((PropertyNode)node).Property switch
    {
        "DistanceTo" or "SlopeTo" => ["Element", "OtherPoint"],
        "MaxInterceptY" or "MinInterceptY" => ["Element", "Slope"],
        "HasIntersection" => ["Element", "OtherLink"],
        _ => ["Element"]
    };

    public override void AddOutputs(Node node, Func<Node, string> linkId)
    {
        AddValueOutput("data:Value", ((PropertyNode)node).Property, GraphEditor.OutputType(node)!.Value);
    }

    public override bool IsBooleanField(string name) => name is "ExtendLink1" or "ExtendLink2";

    public override IReadOnlyList<string>? Choices(Node node, string name, Graph root)
    {
        if (name != "Property") return null;
        var property = (PropertyNode)node;
        string? sourceId = property.DataInputs?.GetValueOrDefault("Element");
        Node? source = GraphEditor.Flatten(root).Nodes.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, sourceId, StringComparison.OrdinalIgnoreCase));
        return PropertyNode.PropertiesFor(source, property.DataInputPorts?.GetValueOrDefault("Element")).ToList();
    }
}
