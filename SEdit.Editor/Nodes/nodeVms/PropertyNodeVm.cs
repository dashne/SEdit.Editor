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
}