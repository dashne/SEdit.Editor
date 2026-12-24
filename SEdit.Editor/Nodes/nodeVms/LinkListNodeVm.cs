using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public abstract class LinkListNodeVm : LinkNodeVm
{
    public override bool IsReference(Node node, string name) => name != "Links" && base.IsReference(node, name);
    public override bool HasLinkPicker(string name) => name == "Links";
    public override bool IsInputConnected(Node node, string name) => name != "Links" && base.IsInputConnected(node, name);
    protected override IEnumerable<string> InputSlots(Node node, string input)
        => input == "Links" ? GraphEditor.LinkInputSlots(node) : [input];
}
