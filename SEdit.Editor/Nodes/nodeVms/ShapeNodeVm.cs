using System.Windows.Input;
using SEdit.Core;

namespace SEdit.Editor.Nodes.nodeVms;

public sealed class ShapeNodeVm : NodeVm
{
    private bool _isPickingShape;
    private bool _isPickingShapeLinks;

    public bool IsPickingShape { get => _isPickingShape; private set => Set(ref _isPickingShape, value); }
    public bool IsPickingShapeLinks { get => _isPickingShapeLinks; private set => Set(ref _isPickingShapeLinks, value); }
    public ICommand? PickShapeAreaCommand { get; set; }
    public ICommand? PickShapeLinksCommand { get; set; }
    public ICommand? FinishShapeLinksCommand { get; set; }
    public ICommand? CancelShapePickCommand { get; set; }
    public ICommand? PickShapeFromListCommand { get; set; }

    public void SetShapePickState(bool isPicking, bool isPickingLinks)
    {
        IsPickingShape = isPicking;
        IsPickingShapeLinks = isPickingLinks;
    }

    public override string? LinksValue(Node node) => ((ShapeNode)node).Links;
}
