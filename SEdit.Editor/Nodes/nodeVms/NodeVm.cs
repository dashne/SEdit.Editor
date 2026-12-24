using System.Collections.ObjectModel;
using System.Windows.Input;
using SEdit.Core;
using Point = System.Windows.Point;

namespace SEdit.Editor.Nodes.nodeVms;

public class NodeVm : Observable
{
    public string NodeType { get; set; } = "";
    private Point _location;
    private string _error = "";
    //private bool _isPickingShape;
    //private bool _isPickingShapeLinks;
    private string _runtimeError = "";
    private bool _isExpanded = true;

    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public bool IsEntry { get; set; }
    public bool IsShape { get; set; }
    public bool IsGroup { get; set; }
    public Dictionary<string, ConnectorVm> DataInputs { get; } = new(StringComparer.Ordinal);
    //public bool IsPickingShape { get => _isPickingShape; private set => Set(ref _isPickingShape, value); }
    //public bool IsPickingShapeLinks { get => _isPickingShapeLinks; private set => Set(ref _isPickingShapeLinks, value); }
    //public ICommand? PickShapeAreaCommand { get; set; }
    //public ICommand? PickShapeLinksCommand { get; set; }
    //public ICommand? FinishShapeLinksCommand { get; set; }
    //public ICommand? CancelShapePickCommand { get; set; }
    //public ICommand? PickShapeFromListCommand { get; set; }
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

    //public void SetShapePickState(bool isPicking, bool isPickingLinks)
    //{
    //    IsPickingShape = isPicking;
    //    IsPickingShapeLinks = isPickingLinks;
    //}

    /// <summary>Ports this node type has besides its exec pins.</summary>
    public virtual void AddOutputs(Node node, Func<Node, string> linkId) { }


    protected virtual bool HasExecInput => true;
    protected virtual string PinTitle(string pin) => pin;
    protected virtual IEnumerable<string> ValueInputs(Node node) => [];
    protected virtual IEnumerable<string> InputSlots(Node node, string input) => [input];
    protected virtual bool IsDataConnected(Node node, string slot) => GraphEditor.HasDataInputConnection(node, slot);
    /// <summary>True when the data inputs are drawn as ports on the left side of the node.</summary>
    protected virtual bool ShowsDataPorts => false;

    public void AddPorts(Node node, Func<Node, string> linkId)
    {
        if (HasExecInput)
            Inputs.Add(new ConnectorVm { Node = this, Pin = "in", Title = IsEntry ? "in (entry)" : "in" });

        var names = ValueInputs(node)
            .Concat(GraphEditor.Fields(node).Select(field => field.Name)
                .Where(field => GraphEditor.IsGeometryReferenceInput(node, field)))
            .Distinct(StringComparer.Ordinal);
        foreach (string input in names)
        foreach (string slot in InputSlots(node, input))
        {
            var connector = new ConnectorVm
            {
                Node = this,
                Pin = $"data:{slot}",
                Field = slot,
                IsValuePort = true,
                DataType = GraphEditor.InputType(node, slot)!.Value,
                Title = input,
                IsConnected = IsDataConnected(node, slot)
            };
            DataInputs[slot] = connector;
            if (ShowsDataPorts) Inputs.Add(connector);
        }

        foreach (var pin in GraphEditor.Pins(node))
            Outputs.Add(new ConnectorVm { Node = this, Pin = pin, Title = PinTitle(pin) });
        AddOutputs(node, linkId);
    }

    protected void AddValueOutput(string pin, string title, DataType type)
        => Outputs.Add(new ConnectorVm { Node = this, Pin = pin, Title = title, IsValuePort = true, DataType = type });

    // ---- property fields ----
    public virtual bool IsReference(Node node, string name) => GraphEditor.IsGeometryReferenceInput(node, name);
    /// <summary>The field lists the earlier points.</summary>
    public virtual bool IsPointReference(string name) => false;
    /// <summary>An empty value of this field means the origin.</summary>
    public virtual bool IsOriginReference(string name) => IsPointReference(name);
    /// <summary>The field is a point list without the origin.</summary>
    public virtual bool IsPointOnlyReference(string name) => false;
    public virtual bool IsLinkChoice(string name) => false;
    public virtual bool IsRefreshedLinkChoice(string name) => false;
    public virtual bool IsTargetField(string name) => false;
    public virtual bool IsBooleanField(string name) => false;
    public virtual bool IsLinkCodeField(Node node, string name) => false;
    public virtual bool HasLinkPicker(string name) => false;
    public virtual bool IsLinkEnabled(Node node) => false;
    public virtual string? FieldLabel(string name) => null;
    public virtual IReadOnlyList<string>? Choices(Node node, string name, Graph root) => null;
    /// <summary>The text of the Links field, for nodes that list connected links in it.</summary>
    public virtual string? LinksValue(Node node) => null;
    public virtual bool IsInputConnected(Node node, string name) => node.DataInputs?.ContainsKey(name) == true;
    public virtual Graph SetLinkEnabled(Graph graph, Node node, bool enabled) => GraphEditor.SetPointLinkEnabled(graph, node.Id, enabled);

    public Point Location
    {
        get => _location;
        set { if (_location != value) { Set(ref _location, value); Moved?.Invoke(this); } }
    }
}
