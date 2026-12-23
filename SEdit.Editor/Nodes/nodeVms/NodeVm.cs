using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace SEdit.Editor;

public class NodeVm : Observable
{
    private Point _location;
    private string _error = "";
    private bool _isPickingShape;
    private bool _isPickingShapeLinks;
    private string _runtimeError = "";
    private bool _isExpanded = true;

    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public bool IsEntry { get; set; }
    public bool IsShape { get; set; }
    public bool IsGroup { get; set; }
    public Dictionary<string, ConnectorVm> DataInputs { get; } = new(StringComparer.Ordinal);
    public bool IsPickingShape { get => _isPickingShape; private set => Set(ref _isPickingShape, value); }
    public bool IsPickingShapeLinks { get => _isPickingShapeLinks; private set => Set(ref _isPickingShapeLinks, value); }
    public ICommand? PickShapeAreaCommand { get; set; }
    public ICommand? PickShapeLinksCommand { get; set; }
    public ICommand? FinishShapeLinksCommand { get; set; }
    public ICommand? CancelShapePickCommand { get; set; }
    public ICommand? PickShapeFromListCommand { get; set; }
    public string Error { get => _error; set => Set(ref _error, value); }
    public string RuntimeError { get => _runtimeError; set => Set(ref _runtimeError, value); }
    public List<ConnectorVm> Inputs { get; } = new();
    public List<ConnectorVm> Outputs { get; } = new();
    public ObservableCollection<FieldVm> Fields { get; } = new();
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            Notify(nameof(IsExpanded));
            Notify(nameof(ExpansionLabel));
            Notify(nameof(ExpansionToolTip));
        }
    }

    public string ExpansionLabel => IsExpanded ? "v" : ">";
    public string ExpansionToolTip => IsExpanded ? "Collapse properties" : "Expand properties";
    public ICommand ToggleExpandedCommand => new RelayCommand(_ => IsExpanded = !IsExpanded);
    public Action<NodeVm>? Moved { get; set; }

    public void SetShapePickState(bool isPicking, bool isPickingLinks)
    {
        IsPickingShape = isPicking;
        IsPickingShapeLinks = isPickingLinks;
    }

    public Point Location
    {
        get => _location;
        set { if (_location != value) { Set(ref _location, value); Moved?.Invoke(this); } }
    }
}
