namespace SEdit.Editor.Nodes.nodeVms;

public sealed class LayoutModeNodeVm : NodeVm
{
    protected override string PinTitle(string pin) => pin switch
    {
        "layout" => "Layout",
        "normal" => "Not layout",
        _ => pin
    };
}
