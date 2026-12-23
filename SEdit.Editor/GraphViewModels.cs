using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SEdit.Core;
using SEdit.Editor.Nodes.nodeVms;
using Point = System.Windows.Point;

namespace SEdit.Editor;

public class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    protected void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RelayCommand(Action<object?> run) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run(parameter);
}

public sealed class ConnectorVm : Observable
{
    private static readonly Brush NumberBrush = new SolidColorBrush(Color.FromRgb(242, 183, 94));
    private static readonly Brush BooleanBrush = new SolidColorBrush(Color.FromRgb(92, 196, 135));
    private static readonly Brush StringBrush = new SolidColorBrush(Color.FromRgb(89, 190, 201));
    private static readonly Brush ElementBrush = new SolidColorBrush(Color.FromRgb(173, 132, 255));
    private Point _anchor;
    private bool _isConnected;

    public required NodeVm Node { get; init; }
    public required string Pin { get; init; }
    public required string Title { get; init; }
    public string? Field { get; init; }
    public bool IsValuePort { get; init; }
    public DataType DataType { get; init; } = DataType.Number;
    public Brush PortBrush => DataType switch
    {
        DataType.Boolean => BooleanBrush,
        DataType.String => StringBrush,
        DataType.Element => ElementBrush,
        _ => NumberBrush
    };
    public bool IsInput => Pin == "in" || Field != null;

    public Point Anchor { get => _anchor; set => Set(ref _anchor, value); }
    public bool IsConnected { get => _isConnected; set => Set(ref _isConnected, value); }
}

public sealed class ConnectionVm
{
    public required ConnectorVm Source { get; init; }
    public required ConnectorVm Target { get; init; }
    public bool IsValue { get; init; }
    public required ICommand DisconnectCommand { get; init; }
}

public sealed class PendingConnectionVm
{
    public ConnectorVm? Source { get; set; }
    public ConnectorVm? Target { get; set; }
    public ICommand? StartCommand { get; init; }
    public ICommand? FinishCommand { get; init; }
}

public sealed class FieldVm(string name, string value, Action<string, string> apply, SuggestProvider suggest,
    bool isReference, IReadOnlyList<string> options, bool isLinkCode = false,
    bool canToggleLink = false, Action<bool>? toggleLink = null, bool isBoolean = false,
    bool boolValue = false, Action<bool>? setBoolean = null, string? labelOverride = null,
    bool linkEnabled = false, IReadOnlyList<ConnectorVm>? inputConnectors = null, bool isInputConnected = false,
    Action? openLinkPicker = null) : Observable
{
    public IReadOnlyList<ConnectorVm> InputConnectors { get; } = inputConnectors ?? Array.Empty<ConnectorVm>();
    public bool IsLinkPicker => openLinkPicker != null;
    public bool CanPickLinks => openLinkPicker != null;
    public ICommand PickLinksCommand => new RelayCommand(_ => openLinkPicker?.Invoke());
    public bool CanEditValue => !isInputConnected;
    public bool CanEdit => IsCodeEnabled && CanEditValue;
    public SuggestProvider Suggest { get; } = suggest;
    public bool IsReference { get; } = isReference;
    private IReadOnlyList<string> _options = options;
    public IReadOnlyList<string> Options => _options;
    public bool IsCombo => IsReference || Options.Count > 0;
    public bool IsBoolean { get; } = isBoolean;
    public bool IsBlenderValue => Name is "Dx" or "Dy" or "Angle" or "Distance" or "Slope" or
        "InterpolateParameter" or "Count" or "Value" or "A" or "B";
    public bool IsTextValue => !IsCombo && !IsBoolean && !IsBlenderValue && Name != "AddLink";
    public ICommand EditExpressionCommand => new RelayCommand(_ => EditExpression());
    public bool CanEditBoolean => IsBoolean;
    public string Label => labelOverride ?? (Name switch
    {
        "GeometryType" => "Type",
        "From" => "From",
        "ReferencePoint" => "Reference",
        "ReverseAngleReference" => "Rev. angle",
        "ExtendLink" => "Extend link",
        "ExtendLink1" => "Extend link 1",
        "ExtendLink2" => "Extend link 2",
        "ExtendSlope" => "Extend slope",
        "ExtendSlope1" => "Extend slope 1",
        "ExtendSlope2" => "Extend slope 2",
        "ReverseSlope" => "Reverse slope",
        "ReverseSlope1" => "Reverse slope 1",
        "ReverseSlope2" => "Reverse slope 2",
        "Dx" => "Delta X",
        "Dy" => "Delta Y",
        "OffsetTarget" => "Offset target",
        "ElevationTarget" => "Elevation",
        "SurfaceTarget" => "Surface",
        "DestinationPoint" => "Destination",
        "InterpolateParameter" => "Factor",
        "ReverseSlopeDirection" => "Rev. slope",
        "Superelevation" => "Superelevation",
        "LinkCode" => "Link code",
        _ => Name
    });
    public string ToolTip => Name switch
    {
        "From" => "Point from which this point is measured.",
        "ReferencePoint" => "Reference point used to define the angle direction.",
        "ReverseAngleReference" => "Reverse the direction used to measure the angle from the reference point.",
        "Dx" => "Horizontal offset (Delta X).",
        "Dy" => "Vertical offset (Delta Y).",
        "OffsetTarget" => "Offset target that overrides the calculated horizontal offset.",
        "ElevationTarget" => "Elevation target that overrides the calculated vertical position.",
        "SurfaceTarget" => "Surface target used to calculate the point position.",
        "DestinationPoint" => "Point toward which this point is interpolated.",
        "InterpolateParameter" => "Interpolation fraction between the From and Destination points.",
        "ReverseSlopeDirection" => "Reverse the direction in which the slope is applied.",
        "ExtendLink" => "Extend the selected link beyond its free endpoint or endpoints for the intersection.",
        "ExtendLink1" => "Extend the first selected link beyond its free endpoint or endpoints for the intersection.",
        "ExtendLink2" => "Extend the second selected link beyond its free endpoint or endpoints for the intersection.",
        "ExtendSlope" => "Extend the slope as a full line through the selected point.",
        "ExtendSlope1" => "Extend slope 1 as a full line through its selected point.",
        "ExtendSlope2" => "Extend slope 2 as a full line through its selected point.",
        "ReverseSlope" => "Mirror the slope ray horizontally through the selected point.",
        "ReverseSlope1" => "Mirror slope 1 horizontally through its selected point.",
        "ReverseSlope2" => "Mirror slope 2 horizontally through its selected point.",
        "Superelevation" => "Superelevation value used to override the slope.",
        "LinkCode" => "Codes assigned to the link created from the From point.",
        "GeometryType" => "Point geometry construction method.",
        _ => Name
    };
    private bool _boolValue = boolValue;

    public bool BoolValue
    {
        get => _boolValue;
        set
        {
            if (_boolValue == value) return;
            _boolValue = value;
            setBoolean?.Invoke(value);
        }
    }
    public bool IsLinkCode { get; } = isLinkCode;
    public bool CanToggleLink { get; } = canToggleLink;
    public bool IsCodeEnabled => !IsLinkCode || (LinkEnabled && CanToggleLink);
    private bool _linkEnabled = isLinkCode && linkEnabled;

    public bool LinkEnabled
    {
        get => _linkEnabled;
        set
        {
            if (_linkEnabled == value) return;
            _linkEnabled = value;
            Notify(nameof(IsCodeEnabled));
            toggleLink?.Invoke(value);
        }
    }
    private string _value = value;
    public string Name { get; } = name;

    public void SetOptions(IReadOnlyList<string> options)
    {
        if (_options.SequenceEqual(options, StringComparer.OrdinalIgnoreCase)) return;
        _options = options;
        Notify(nameof(Options));
        Notify(nameof(IsCombo));
        Notify(nameof(IsTextValue));
    }

    public string Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            apply(Name, value);
        }
    }

    public void RefreshValue(string value)
    {
        if (_value == value) return;
        _value = value;
        Notify(nameof(Value));
    }

    private void EditExpression()
    {
        if (!CanEdit) return;
        var editor = new ExpressionEditorWindow(Name, Value, IsBlenderValue)
        {
            Owner = Application.Current?.MainWindow
        };
        if (editor.ShowDialog() == true) Value = editor.ExpressionText;
    }
}

public sealed class ParamVm : Observable
{
    private string? _pendingDefaultEdit;
    private string? _defaultValidationError;

    public sealed record TypeOption(ParamType Value, string Label);

    public static ParamDirection[] Directions { get; } = Enum.GetValues<ParamDirection>();
    public static TypeOption[] Types { get; } =
    [
        new(ParamType.Integer, "Integer"),
        new(ParamType.Double, "Double"),
        new(ParamType.String, "String"),
        new(ParamType.Grade, "Grade"),
        new(ParamType.Slope, "Slope"),
        new(ParamType.Boolean, "Yes/No"),
        new(ParamType.Enum, "Enum"),
        new(ParamType.Superelevation, "Superelevation"),
        new(ParamType.SuperelevationAxisOfRotation, "Superelevation Axis of Rotation"),
        new(ParamType.SlopeDirection, "Slope Direction"),
        new(ParamType.PotentialPivot, "Potential Pivot")
    ];
    public static string[] SideValues { get; } = [nameof(SASide.None), nameof(SASide.Right), nameof(SASide.Left)];
    public static string[] BooleanValues { get; } = ["No", "Yes"];

    public required string Name { get; init; }
    public required string DefaultText { get; init; }
    public string[] BuiltInEnumValues { get; init; } = [];
    public string DefaultEnumText { get; init; } = "";
    public ParamDirection Direction { get; init; }
    public ParamType Type { get; init; }
    public string ChoicesText { get; init; } = "";
    public string DisplayText { get; init; } = "";
    public Action<string, string>? Rename { get; init; }   // old name, new name
    public Action<string, string>? Default { get; init; }  // name, text
    public Action<string, Func<Parameter, Parameter>>? Change { get; init; }

    public bool IsSide => string.Equals(Name, "Side", StringComparison.OrdinalIgnoreCase);
    public bool IsBoolean => Type == ParamType.Boolean;
    public bool CanEditDefinition => !IsSide;
    public Visibility ChoicesVisibility => Type == ParamType.Enum && !IsSide ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SideValueVisibility => IsSide ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BooleanValueVisibility => IsBoolean ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BuiltInEnumValueVisibility => Type.IsBuiltInEnum() ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DefaultValueVisibility => IsSide || IsBoolean || Type.IsBuiltInEnum() ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SideTypeVisibility => IsSide ? Visibility.Visible : Visibility.Collapsed;
    public Visibility StandardTypeVisibility => IsSide ? Visibility.Collapsed : Visibility.Visible;

    public string SideValueEdit
    {
        get
        {
            if (!double.TryParse(DefaultText, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double value) ||
                value is not (-1 or 0 or 1)) return nameof(SASide.None);
            return ((SASide)(int)value).ToString();
        }
        set
        {
            if (IsSide && Enum.TryParse(value, out SASide side) && Enum.IsDefined(typeof(SASide), side) && value != SideValueEdit)
                Default?.Invoke(Name, ((int)side).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public string BooleanValueEdit
    {
        get => double.TryParse(DefaultText, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double value) && value != 0
            ? "Yes" : "No";
        set
        {
            if (IsBoolean && value is "Yes" or "No" && value != BooleanValueEdit)
                Default?.Invoke(Name, value == "Yes" ? "1" : "0");
        }
    }

    public string BuiltInEnumValueEdit
    {
        get => DefaultEnumText;
        set
        {
            if (!Type.IsBuiltInEnum() || value == DefaultEnumText) return;
            EnumChoice? choice = Type.CreateChoices()?.FirstOrDefault(candidate => candidate.Name == value);
            if (choice != null)
                Default?.Invoke(Name, choice.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public string NameEdit
    {
        get => Name;
        set { if (value != Name) Rename?.Invoke(Name, value); }
    }

    public string DefaultEdit
    {
        get => _pendingDefaultEdit ?? DefaultText;
        set
        {
            if (Type is ParamType.Grade or ParamType.Slope)
            {
                if (value == DefaultText)
                {
                    _pendingDefaultEdit = null;
                    SetDefaultValidationError(null);
                    return;
                }

                _pendingDefaultEdit = value;
                if (!TryParseFormattedDefault(value, Type, out double parsed, out string error))
                {
                    SetDefaultValidationError(error);
                    return;
                }

                _pendingDefaultEdit = null;
                SetDefaultValidationError(null);
                Default?.Invoke(Name, parsed.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                return;
            }

            if (value != DefaultText) Default?.Invoke(Name, value);
        }
    }

    private static bool TryParseFormattedDefault(string text, ParamType type, out double value, out string error)
    {
        string number = text.Trim();
        if (type == ParamType.Grade)
        {
            if (number.EndsWith('%')) number = number[..^1].TrimEnd();
        }
        else if (number.EndsWith(":1", StringComparison.Ordinal))
            number = number[..^2].TrimEnd();
        else if (number.Contains(':'))
        {
            value = 0;
            error = "Enter a slope as X or X:1.";
            return false;
        }

        if (!double.TryParse(number, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double parsed) || !double.IsFinite(parsed))
        {
            value = 0;
            error = type == ParamType.Grade
                ? "Enter a finite percent, such as 2 or 2%."
                : "Enter a finite X value, such as 2 or 2:1.";
            return false;
        }

        parsed = Math.Round(parsed, 3, MidpointRounding.AwayFromZero);
        value = type == ParamType.Grade ? parsed / 100 : parsed;
        error = "";
        return true;
    }

    private void SetDefaultValidationError(string? error)
    {
        if (_defaultValidationError == error) return;
        _defaultValidationError = error;
        Notify(nameof(DefaultValidationError));
        Notify(nameof(HasDefaultValidationError));
    }

    public bool IsStringDefault => Type == ParamType.String;
    public bool IsNumericDefault => !IsStringDefault;
    public string DefaultValidationError => _defaultValidationError ?? "";
    public bool HasDefaultValidationError => !string.IsNullOrEmpty(_defaultValidationError);

    public static string FormatDefault(Parameter parameter) => parameter.Type switch
    {
        ParamType.String => parameter.Text ?? "",
        ParamType.Grade => $"{(parameter.Default * 100).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}%",
        ParamType.Slope => $"{parameter.Default.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}:1",
        _ => parameter.Default.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
    };

    public string DisplayEdit
    {
        get => DisplayText;
        set { if (value != DisplayText) Change?.Invoke(Name, p => p with { Display = value.Trim().Length == 0 ? null : value.Trim() }); }
    }

    public TypeOption SelectedTypeEdit
    {
        get => Types.First(option => option.Value == Type);
        set { if (value != null && value.Value != Type) TypeEdit = value.Value; }
    }

    public ParamDirection DirectionEdit
    {
        get => Direction;
        set { if (value != Direction) Change?.Invoke(Name, p => p with { Direction = value }); }
    }

    public ParamType TypeEdit
    {
        get => Type;
        set
        {
            if (value == Type) return;
            Change?.Invoke(Name, p => ChangeType(p, value));
        }
    }

    private static Parameter ChangeType(Parameter parameter, ParamType type)
    {
        if (type == ParamType.String)
            return parameter with { Type = type, Choices = null, Text = "", Default = 0 };
        if (type == ParamType.Integer)
            return parameter with { Type = type, Choices = null, Text = null, Default = Math.Round(parameter.Default) };
        if (type == ParamType.Boolean)
            return parameter with { Type = type, Choices = null, Text = null, Default = parameter.Default == 0 ? 0 : 1 };

        List<EnumChoice>? choices = type.CreateChoices();
        double defaultValue = choices == null || choices.Any(choice => choice.Value == parameter.Default)
            ? parameter.Default
            : choices[0].Value;
        return parameter with { Type = type, Choices = choices, Text = null, Default = defaultValue };
    }

    /// <summary>"Right=0, Left=1"; the first choice becomes the default when the old default is gone.</summary>
    public string ChoicesEdit
    {
        get => ChoicesText;
        set
        {
            if (value == ChoicesText) return;
            Change?.Invoke(Name, p =>
            {
                var choices = new List<EnumChoice>();
                foreach (string part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var bits = part.Split('=', 2, StringSplitOptions.TrimEntries);
                    if (bits.Length != 2 || !double.TryParse(bits[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double key))
                        throw new FormatException($"'{part}': write Name=Number, for example Right=0, Left=1");
                    choices.Add(new EnumChoice(bits[0], key));
                }
                double def = choices.Any(c => c.Value == p.Default) || choices.Count == 0 ? p.Default : choices[0].Value;
                return p with { Choices = choices, Default = def };
            });
        }
    }

}

public sealed class TargetParameterVm : Observable
{
    private double _value;
    private bool _isEnabled;
    private TargetParameterType _type;
    private ParamDirection _direction;

    public required string Name { get; init; }
    public string? DisplayName { get; init; }
    public Action<string, string>? Rename { get; init; }
    public Action<string, string?>? DisplayNameChanged { get; init; }
    public Action<string, double>? ValueChanged { get; init; }
    public Action<string, string>? InvalidValueText { get; init; }
    public Action<string, bool>? EnabledChanged { get; init; }
    public Action<string, TargetParameterType>? TypeChanged { get; init; }
    public Action<string, ParamDirection>? DirectionChanged { get; init; }
    public IReadOnlyList<TargetParameterType> TargetTypes { get; } = Enum.GetValues<TargetParameterType>();
    public IReadOnlyList<ParamDirection> Directions { get; } = Enum.GetValues<ParamDirection>();

    public TargetParameterType Type
    {
        get => _type;
        set
        {
            if (_type == value) return;
            Set(ref _type, value);
            TypeChanged?.Invoke(Name, value);
        }
    }

    public ParamDirection Direction
    {
        get => _direction;
        set
        {
            if (_direction == value) return;
            Set(ref _direction, value);
            DirectionChanged?.Invoke(Name, value);
        }
    }

    public string NameEdit
    {
        get => Name;
        set { if (value != Name) Rename?.Invoke(Name, value); }
    }

    public string DisplayNameEdit
    {
        get => DisplayName ?? string.Empty;
        set
        {
            string? displayName = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (!string.Equals(displayName, DisplayName, StringComparison.Ordinal))
                DisplayNameChanged?.Invoke(Name, displayName);
        }
    }

    public double Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            Set(ref _value, value);
            Notify(nameof(ValueText));
            ValueChanged?.Invoke(Name, value);
        }
    }

    public string ValueText
    {
        get => _value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            if (double.TryParse(value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double parsed))
                Value = parsed;
            else
                InvalidValueText?.Invoke(Name, value);
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            Set(ref _isEnabled, value);
            EnabledChanged?.Invoke(Name, value);
        }
    }

    internal void RefreshValue(double value)
    {
        if (_value == value) return;
        _value = value;
        Notify(nameof(Value));
        Notify(nameof(ValueText));
    }
}

/// <summary>Presents a Graph as nodes and exec connections. All edits go through GraphEditor.</summary>
public sealed class GraphVm : Observable
{
    private Graph _graph;   // the level being shown (the root, or the inside of a group)
    private readonly List<string> _path = new();
    private Graph _root;
    private readonly Action<Graph, bool> _changed;
    private NodeVm? _selected;
    private bool _loading;
    private ParamVm? _selectedParameter;
    private TargetParameterVm? _selectedTargetParameter;
    private string? _selectedParameterName;
    private string? _selectedTargetParameterName;
    private string? _editingSurfaceName;
    private bool _isSurfaceEditMode;
    private bool _rebuildingParameterRows;
    private bool _rebuildingTargetRows;
    private IReadOnlyList<TraceStep>? _executionTrace;
    private IReadOnlyDictionary<string, List<string>> _loopOutputLinkIds =
        new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, List<string>> _offsetOutputLinkIds =
        new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<NodeVm> Nodes { get; } = new();
    public ObservableCollection<ConnectionVm> Connections { get; } = new();
    public ObservableCollection<FieldVm> Fields { get; } = new();
    public ObservableCollection<ParamVm> Parameters { get; } = new();
    public ObservableCollection<TargetParameterVm> TargetParameters { get; } = new();
    public IReadOnlyList<string> SidebarTabNames { get; } =
        ["Subassembly Settings", "Parameters", "Targets", "Superelevation", "Cant"];
    public ParamVm? SelectedParameter
    {
        get => _selectedParameter;
        set
        {
            if (_selectedParameter == value) return;
            _selectedParameter = value;
            if (!_rebuildingParameterRows) _selectedParameterName = value?.Name;
            Notify(nameof(SelectedParameter));
            Notify(nameof(CanDeleteSelectedParameter));
        }
    }

    public void SetExecutionTrace(IReadOnlyList<TraceStep> trace,
        IReadOnlyDictionary<string, List<string>>? loopOutputLinkIds = null,
        IReadOnlyDictionary<string, List<string>>? offsetOutputLinkIds = null)
    {
        _executionTrace = trace;
        _loopOutputLinkIds = loopOutputLinkIds ?? new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        _offsetOutputLinkIds = offsetOutputLinkIds ?? new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var models = GraphEditor.AllNodes(_graph.Nodes).ToDictionary(node => node.Id, StringComparer.OrdinalIgnoreCase);
        foreach (NodeVm nodeVm in Nodes)
            if (models.TryGetValue(nodeVm.Id, out Node? model))
            {
                RefreshReferenceOptions(nodeVm.Fields, model);
                RefreshConnectedLinkField(nodeVm.Fields, model);
            }
        if (_selected != null && models.TryGetValue(_selected.Id, out Node? selectedModel))
        {
            RefreshReferenceOptions(Fields, selectedModel);
            RefreshConnectedLinkField(Fields, selectedModel);
        }
    }

    private void RefreshConnectedLinkField(IEnumerable<FieldVm> fields, Node node)
    {
        if (node is not (OffsetGeometryNode or LoopGeometryNode or ShapeNode)) return;
        FieldVm? field = fields.FirstOrDefault(candidate => candidate.Name == "Links");
        if (field == null) return;
        string value = node switch
        {
            OffsetGeometryNode offset => offset.Links,
            LoopGeometryNode loop => loop.Links,
            ShapeNode shape => shape.Links,
            _ => ""
        };
        field.RefreshValue(ConnectedLinkDisplayValue(node, value));
    }

    private void RefreshReferenceOptions(IEnumerable<FieldVm> fields, Node node)
    {
        foreach (FieldVm field in fields)
        {
            if (IsLinkReferenceField(node, field.Name))
                field.SetOptions(LinkOptions(node.Id));
            else if (IsPointReferenceField(node, field.Name))
                field.SetOptions(PointOptions(node.Id));
            else if (node is LinkNode && field.Name is "Start" or "End")
                field.SetOptions(PointOptions(node.Id));
            else if (node is CallNode && field.Name == "At")
                field.SetOptions(PointOptions(node.Id, includeOrigin: false));
        }
    }

    private static bool IsLinkReferenceField(Node node, string name) =>
        (node is AuxiliaryIntersectionNode or IntersectionPointNode) && name is "Link1" or "Link2" or "Link" ||
        node is FilletArcNode && name is "FirstLink" or "SecondLink";

    private static bool IsPointReferenceField(Node node, string name) =>
        ((node is AuxiliaryCurveNode or CurveNode) && name is "StartPoint" or "CenterPoint" or "ArcPoint" or "EndPoint") ||
        ((node is AuxiliaryIntersectionNode or IntersectionPointNode) && name is "Point" or "Point1" or "Point2") ||
        (node is PointNode && name is "From" or "ReferencePoint" or "DestinationPoint");
    public TargetParameterVm? SelectedTargetParameter
    {
        get => _selectedTargetParameter;
        set
        {
            if (_selectedTargetParameter == value) return;
            _selectedTargetParameter = value;
            if (!_rebuildingTargetRows) _selectedTargetParameterName = value?.Name;
            if (_isSurfaceEditMode &&
                (value?.Type != TargetParameterType.Surface ||
                 !string.Equals(value.Name, _editingSurfaceName, StringComparison.OrdinalIgnoreCase)))
                SetSurfaceEditMode(false);
            Notify(nameof(SelectedTargetParameter));
            Notify(nameof(CanEditSurface));
            Notify(nameof(SurfaceEditButtonText));
        }
    }
    public ICommand AddParameterCommand { get; }
    public ICommand InsertParameterCommand { get; }
    public ICommand DeleteSelectedParameterCommand { get; }
    public bool CanDeleteSelectedParameter => SelectedParameter?.CanEditDefinition == true;

    public IReadOnlyDictionary<string, double> PreviewValues =>
        _graph.Parameters.ToDictionary(p => p.Name, p => p.Default);
    private bool _isLayoutMode;
    public bool IsLayoutMode
    {
        get => _isLayoutMode;
        set
        {
            if (_isLayoutMode == value) return;
            _isLayoutMode = value;
            if (value) SetSurfaceEditMode(false);
            Notify(nameof(IsLayoutMode));
            Notify(nameof(CanEditSurface));
            Notify(nameof(PreviewTargetValues));
            Notify(nameof(TargetGuides));
            Notify(nameof(SurfaceProfiles));
        }
    }
    public IReadOnlyDictionary<string, Target> PreviewTargetValues
    {
        get
        {
            if (IsLayoutMode) return new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
            return _graph.TargetParameters.Where(target => target.IsEnabled)
                .ToDictionary(target => target.Name, target => target.Type switch
                    {
                        TargetParameterType.Offset => new Target(Offset: Math.Round(target.Value, 3)),
                        TargetParameterType.Elevation => new Target(Elevation: Math.Round(target.Value, 3)),
                        TargetParameterType.Surface => new Target(
                            SurfaceVertices: target.SurfaceVertices,
                            SurfaceElevation: Math.Round(target.Value, 3)),
                        _ => throw new InvalidOperationException($"Unsupported target type '{target.Type}'.")
                    },
                    StringComparer.OrdinalIgnoreCase);
        }
    }
    public IReadOnlyList<(string Name, double Value, bool IsEnabled, IReadOnlyList<SurfaceVertex> Vertices)> SurfaceProfiles =>
        IsLayoutMode ? Array.Empty<(string, double, bool, IReadOnlyList<SurfaceVertex>)>() : _graph.TargetParameters
            .Where(target => target.Type == TargetParameterType.Surface)
            .Select(target => (target.Name, target.Value, target.IsEnabled,
                (IReadOnlyList<SurfaceVertex>)(target.SurfaceVertices ?? [])))
            .ToList();
    public bool IsSurfaceEditMode => _isSurfaceEditMode;
    public string? EditingSurfaceName => _editingSurfaceName;
    public bool CanEditSurface => !IsLayoutMode && (_isSurfaceEditMode || SelectedTargetParameter?.Type == TargetParameterType.Surface);
    public string SurfaceEditButtonText => _isSurfaceEditMode ? "Done" : "Edit profile";
    public IReadOnlyList<(string Name, TargetParameterType Type, double Value)> TargetGuides
    {
        get
        {
            if (IsLayoutMode) return Array.Empty<(string, TargetParameterType, double)>();
            return TargetParameters.Where(target => target.IsEnabled && target.Type != TargetParameterType.Surface)
                .Select(target => (target.Name, target.Type, Math.Round(target.Value, 3))).ToList();
        }
    }
    public ObservableCollection<string> SelectedPins { get; } = new();
    public ICommand GroupCommand { get; }
    public ICommand UngroupCommand { get; }
    public ICommand EnterGroupCommand { get; }
    public ICommand ExitGroupCommand { get; }
    public string Breadcrumb => _path.Count == 0 ? "Main" : "Main > " + string.Join(" > ", _path);
    public bool IsInGroup => _path.Count > 0;

    private Graph Commit()
    {
        _root = GraphEditor.WithScope(_root, _path, _graph);
        return _root;
    }

    public bool GroupNodes(IReadOnlyList<string> ids) => Edit(g => GraphEditor.GroupSelected(g, ids));

    public bool Ungroup(string id) => Edit(g => GraphEditor.Ungroup(g, id));

    public bool AddNodeAt(string kind, double centerX, double centerY) =>
        Edit(g => AddNode(g, kind, _root, new NodePos(centerX - 110, centerY - 30)));

    public void EnterGroup(string id)
    {
        if (_graph.Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase)) is not GroupNode group) return;
        _path.Add(group.Id);
        SetScope();
    }

    private void SetScope()
    {
        _graph = GraphEditor.Scope(_root, _path);
        Rebuild();
        Selected = null;
        Notify(nameof(Breadcrumb));
        Notify(nameof(IsInGroup));
    }
    public ObservableCollection<object> SelectedNodes { get; } = new();
    //private Graph Commit()
    //{
    //    _root = _graph;
    //    return _root;
    //}
    public PendingConnectionVm Pending { get; }
    public string Error { get; private set; } = "";
    public string Summary { get; private set; } = "";

    public void SetExecutionIssues(IEnumerable<ExecutionIssue> issues)
    {
        foreach (NodeVm node in Nodes) node.RuntimeError = "";
        foreach (var group in issues.GroupBy(issue => issue.NodeId, StringComparer.OrdinalIgnoreCase))
        {
            NodeVm? node = Nodes.FirstOrDefault(candidate => string.Equals(candidate.Id, group.Key, StringComparison.OrdinalIgnoreCase));
            if (node != null) node.RuntimeError = string.Join("\n", group.Select(issue => issue.Message));
        }
    }

    private List<Issue> ValidateGraph()
    {
        List<Issue> issues = GraphValidator.Validate(_root);
        Summary = issues.Count == 0 ? "" : $"{issues.Count} problem(s)";
        Notify(nameof(Summary));
        return issues;
    }

    private void RefreshNodeValidationErrors(IReadOnlyCollection<Issue> issues)
    {
        foreach (NodeVm node in Nodes)
            node.Error = string.Join("\n", issues.Where(issue => issue.NodeId == node.Id)
                .Select(issue => $"{issue.Field}: {issue.Message}"));
    }

    private static string NodeValidationError(IEnumerable<Issue> issues, string nodeId) =>
        string.Join("\n", issues.Where(issue => issue.NodeId == nodeId)
            .Select(issue => $"{issue.Field}: {issue.Message}"));

    public ICommand AddCommand { get; }
    public ICommand AddTargetCommand { get; }
    public ICommand InsertTargetCommand { get; }
    public ICommand DeleteSelectedTargetCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand EntryCommand { get; }
    public ICommand ClearPinCommand { get; }
    public event Action<string>? ShapeAreaPickRequested;
    public event Action<string>? ShapeLinksPickRequested;
    public event Action<string>? ShapeLinksFinishRequested;
    public event Action<string>? ShapePickCancelRequested;
    public event Action<string>? ShapeListPickRequested;
    public event Action<string, string>? LinkListPickRequested;

    public NodeVm? Selected
    {
        get => _selected;
        set
        {
            Set(ref _selected, value);
            Notify(nameof(CanPickShape));
            Notify(nameof(HasSelectedNode));
            LoadFields();
        }
    }

    public bool CanPickShape => Selected?.IsShape == true;
    public bool HasSelectedNode => Selected != null;

    public GraphVm(Graph graph, Action<Graph, bool> changed)
    {
        _graph = _root = graph;
        _changed = changed;

        Pending = new PendingConnectionVm
        {
            StartCommand = new RelayCommand(_ => { }),
            FinishCommand = new RelayCommand(target => Finish(target as ConnectorVm))
        };
        AddParameterCommand = new RelayCommand(_ => AddParameter(insertBeforeSelection: false));
        InsertParameterCommand = new RelayCommand(_ => AddParameter(insertBeforeSelection: true));
        DeleteSelectedParameterCommand = new RelayCommand(_ => DeleteSelectedParameter());
        AddTargetCommand = new RelayCommand(_ => AddTarget(insertBeforeSelection: false));
        InsertTargetCommand = new RelayCommand(_ => AddTarget(insertBeforeSelection: true));
        DeleteSelectedTargetCommand = new RelayCommand(_ => DeleteSelectedTarget());
        //AddCommand = new RelayCommand(kind => Edit(g => AddNode(g, (string)kind!, g)));

        AddCommand = new RelayCommand(kind => Edit(g => AddNode(g, (string)kind!, _root)));
        GroupCommand = new RelayCommand(_ =>
        {
            var ids = SelectedNodes.OfType<NodeVm>().Select(n => n.Id).ToList();
            if (ids.Count == 0 && Selected != null) ids.Add(Selected.Id);
            GroupNodes(ids);
        });
        UngroupCommand = new RelayCommand(_ => { if (Selected != null) Ungroup(Selected.Id); });
        EnterGroupCommand = new RelayCommand(_ => { if (Selected != null) EnterGroup(Selected.Id); });
        ExitGroupCommand = new RelayCommand(_ =>
        {
            if (_path.Count == 0) return;
            _path.RemoveAt(_path.Count - 1);
            SetScope();
        });

        DeleteCommand = new RelayCommand(id =>
        {
            string? nodeId = id as string ?? Selected?.Id;
            if (nodeId != null) Edit(g => GraphEditor.Remove(g, nodeId));
        });
        EntryCommand = new RelayCommand(_ => { if (Selected != null) Edit(g => GraphEditor.SetEntry(g, Selected.Id)); });
        ClearPinCommand = new RelayCommand(pin => ClearSelectedPin((string)pin!));
        Rebuild();
    }

    public void SetShapePickState(string? nodeId, bool isPickingLinks)
    {
        foreach (var node in Nodes.Where(n => n.IsShape))
        {
            bool active = node.Id == nodeId;
            node.SetShapePickState(active, active && isPickingLinks);
        }
    }

    /// <summary>Called when the graph was changed somewhere else (the preview).</summary>
    public void Reload(Graph graph)
    {
        _root = _graph = graph;
        try { _graph = GraphEditor.Scope(_root, _path); }
        catch (Exception) { _path.Clear(); _graph = _root; Notify(nameof(Breadcrumb)); Notify(nameof(IsInGroup)); }
        string? keep = Selected?.Id;
        Rebuild();
        Selected = Nodes.FirstOrDefault(n => n.Id == keep);
    }

    private static Graph AddNode(Graph g, string kind, Graph idSource, NodePos? position = null)
    {
        string prefix = kind switch
        {
            "Point" => "P",
            "AuxiliaryPoint" => "AP",
            "IntersectionPoint" => "IP",
            "GetMarkPoint" => "MP",
            "FilletArc" => "FA",
            "OffsetGeometry" => "OG",
            "LoopGeometry" => "LG",
            "SurfaceLink" => "SL",
            "Curve" => "CR",
            "AuxiliaryCurve" => "AC",
            "AuxiliarySurfaceLink" => "ASL",
            "AuxiliaryIntersection" => "AI",
            "AuxiliaryMarkPoint" => "AMP",
            "Link" => "L",
            "AuxiliaryLink" => "AL",
            "Shape" => "S",
            "Property" => "R",
            "Baseline" => "BL",
            "SE" => "SE",
            "Cant" => "C",
            "Math" => "M",
            "Logic" => "G",
            "LayoutMode" => "LM",
            _ => kind[..1].ToUpperInvariant()
        };
        //string id = GraphEditor.NewId(idSource, prefix);
        string id = GraphEditor.NewId(idSource, prefix); // unique over the whole graph, groups included
        double x = position?.X ?? 40 + g.Nodes.Count % 4 * 230;
        double y = position?.Y ?? 40 + g.Nodes.Count / 4 * 160;
        (string surfaceStartPointName, string surfaceEndPointName) = kind switch
        {
            "AuxiliarySurfaceLink" => GraphEditor.NewSurfaceLinkPointNames(idSource),
            "SurfaceLink" => GraphEditor.NewSurfaceLinkPointNames(idSource, "P"),
            "DaylightRounding" => GraphEditor.NewSurfaceLinkPointNames(idSource, "P"),
            "FilletArc" => GraphEditor.NewSurfaceLinkPointNames(idSource, "P"),
            "OffsetGeometry" => GraphEditor.NewSurfaceLinkPointNames(idSource, "P"),
            "LoopGeometry" => GraphEditor.NewSurfaceLinkPointNames(idSource, "P"),
            _ => ("", "")
        };
        Node node = kind switch
        {
            "Point" => new PointNode { Id = id },
            "AuxiliaryPoint" => new AuxiliaryPointNode { Id = id },
            "IntersectionPoint" => new IntersectionPointNode { Id = id, PointId = GraphEditor.NewId(idSource, "P") },
            "GetMarkPoint" => new GetMarkPointNode { Id = id, PointId = GraphEditor.NewId(idSource, "P"), MarkName = GraphEditor.NewId(idSource, "Mark") },
            "FilletArc" => new FilletArcNode
            {
                Id = id, LinkId = GraphEditor.NewId(idSource, "L"),
                StartPointName = surfaceStartPointName, EndPointName = surfaceEndPointName,
                Start = surfaceStartPointName, End = surfaceEndPointName
            },
            "OffsetGeometry" => new OffsetGeometryNode
            {
                Id = id, LinkId = GraphEditor.NewId(idSource, "L"), OffsetNumber = GraphEditor.NewId(idSource, "O"),
                StartPointName = surfaceStartPointName, EndPointName = surfaceEndPointName,
                Start = surfaceStartPointName, End = surfaceEndPointName
            },
            "LoopGeometry" => new LoopGeometryNode
            {
                Id = id, LinkId = GraphEditor.NewId(idSource, "L"), LoopNumber = GraphEditor.NewId(idSource, "Loop"),
                StartPointName = surfaceStartPointName, EndPointName = surfaceEndPointName,
                Start = surfaceStartPointName, End = surfaceEndPointName
            },
            "SurfaceLink" => new SurfaceLinkNode
            {
                Id = id, LinkId = GraphEditor.NewId(idSource, "L"),
                StartPointName = surfaceStartPointName, EndPointName = surfaceEndPointName
            },
            "Curve" => new CurveNode { Id = id, LinkId = GraphEditor.NewId(idSource, "L"), Start = "", End = "" },
            "DaylightRounding" => new DaylightRoundingNode
            {
                Id = id, LinkId = GraphEditor.NewId(idSource, "L"),
                StartPointName = surfaceStartPointName, EndPointName = surfaceEndPointName,
                Start = surfaceStartPointName, End = surfaceEndPointName
            },
            "AuxiliaryCurve" => new AuxiliaryCurveNode { Id = id, Start = "", End = "" },
            "AuxiliarySurfaceLink" => new AuxiliarySurfaceLinkNode { Id = id, StartPointName = surfaceStartPointName, EndPointName = surfaceEndPointName },
            "AuxiliaryIntersection" => new AuxiliaryIntersectionNode { Id = id },
            "AuxiliaryMarkPoint" => new AuxiliaryMarkPointNode { Id = id, MarkName = id },
            "Link" => new LinkNode { Id = id, Start = "", End = "" },
            "AuxiliaryLink" => new AuxiliaryLinkNode { Id = id, Start = "", End = "" },
            "Set" => new SetNode { Id = id, Variable = "v", Value = "0" },
            "Branch" => new BranchNode { Id = id, Condition = "1" },
            "LayoutMode" => new LayoutModeNode { Id = id },
            "Loop" => new LoopNode { Id = id, Count = "1", Body = "" },
            "Call" => new CallNode { Id = id, Function = "" },
            "Shape" => new ShapeNode { Id = id, Links = "" },
            "Output" => new OutputNode { Id = id, Parameter = "", Value = "0" },
            "Property" => new PropertyNode { Id = id },
            "Baseline" => new BaselineNode { Id = id },
            "SE" => new SENode { Id = id },
            "Cant" => new CantNode { Id = id },
            "Math" => new MathNode { Id = id },
            "Logic" => new LogicNode { Id = id },
            _ => throw new ArgumentException(kind)
        };
        return GraphEditor.Add(g, node with { Pos = new NodePos(x, y) });
    }

    private bool Edit(Func<Graph, Graph> change, bool wholeGraph = false)
    {
        try
        {
            if (wholeGraph)
            {
                _root = change(_root);
                _graph = GraphEditor.Scope(_root, _path);
            }
            else _graph = change(_graph);
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            OnError();
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(RebuildParameters)); // put the boxes back
            return false;
        }
        Error = "";
        string? keep = Selected?.Id;
        Graph updated = Commit();
        Rebuild();
        Selected = Nodes.FirstOrDefault(n => n.Id == keep);
        _changed(updated, true);
        return true;
    }

    private void Finish(ConnectorVm? target)
    {
        var source = Pending.Source;
        if (source == null || target == null || source.IsInput == target.IsInput) return;
        var (output, input) = source.IsInput ? (target, source) : (source, target);
        if (output.IsValuePort != input.IsValuePort)
        {
            Error = "Connect a data output to a compatible data input, or an execution pin to an execution pin.";
            OnError();
            return;
        }

        if (output.IsValuePort)
        {
            if (input.Field is null)
            {
                Error = "The data connection must end at a data input.";
                OnError();
                return;
            }
            Edit(g => GraphEditor.ConnectData(g, output.Node.Id, input.Node.Id, input.Field, output.Pin));
        }
        else
        {
            Edit(g => GraphEditor.Connect(g, output.Node.Id, output.Pin, input.Node.Id));
        }
    }

    private void ClearSelectedPin(string pin)
    {
        if (Selected == null) return;
        const string valuePrefix = "Value: ";
        if (pin.StartsWith("Data: ", StringComparison.Ordinal))
        {
            string input = pin[6..];
            Edit(g => GraphEditor.DisconnectData(g, Selected.Id, input));
        }
        else if (pin.StartsWith(valuePrefix, StringComparison.Ordinal))
        {
            string field = pin[valuePrefix.Length..];
            Edit(g => GraphEditor.DisconnectValue(g, Selected.Id, field));
        }
        else
        {
            Edit(g => GraphEditor.Disconnect(g, Selected.Id, pin));
        }
    }

    private void DisconnectConnection(ConnectorVm source, ConnectorVm target)
    {
        if (source.IsValuePort)
        {
            if (target.Field is null) return;
            Edit(g => GraphEditor.DisconnectData(g, target.Node.Id, target.Field));
        }
        else
        {
            Edit(g => GraphEditor.Disconnect(g, source.Node.Id, source.Pin));
        }
    }

    private ConnectionVm CreateConnection(ConnectorVm source, ConnectorVm target) => new()
    {
        Source = source,
        Target = target,
        IsValue = source.IsValuePort,
        DisconnectCommand = new RelayCommand(_ => DisconnectConnection(source, target))
    };

    private void Rebuild()
    {
        _loading = true;
        Nodes.Clear();
        Connections.Clear();

        RebuildParameters();
        RebuildTargetParameters();
        //var issues = GraphValidator.Validate(_graph);
        var issues = ValidateGraph();

        int index = 0;
        var positions = _graph.Nodes.Select((node, nodeIndex) =>
        {
            var position = node.Pos ?? new NodePos(40 + nodeIndex % 4 * 230, 40 + nodeIndex / 4 * 160);
            return (node.Id, Position: new Point(position.X, position.Y));
        }).ToDictionary(item => item.Id, item => item.Position, StringComparer.OrdinalIgnoreCase);
        foreach (var node in _graph.Nodes)
        {
            var location = positions[node.Id];
            index++;

            string title = node is GroupNode group
                ? string.IsNullOrWhiteSpace(group.Title) ? "Group" : group.Title
                : $"{(node is DaylightRoundingNode ? "Daylight Rounding" : node is IntersectionPointNode ? "Intersection Point" : node is GetMarkPointNode ? "Get Mark Point" : node is FilletArcNode ? "Fillet Arc" : node is OffsetGeometryNode ? "Offset Geometry" : node is LoopGeometryNode ? "Loop Geometry" : node is SurfaceLinkNode ? "Surface Link" : node is CurveNode ? "Curve" : node is AuxiliaryCurveNode ? "Auxiliary Curve" : node is AuxiliarySurfaceLinkNode ? "Auxiliary Surface Link" : node is AuxiliaryIntersectionNode ? "Auxiliary Intersection" : node is AuxiliaryMarkPointNode ? "Auxiliary Mark Point" : node is PropertyNode ? "Property" : node is LayoutModeNode ? "Layout mode" : node is AuxiliaryPointNode ? "Auxiliary Point" : node is AuxiliaryLinkNode ? "Auxiliary Link" : node.GetType().Name.Replace("Node", ""))}  {node.Id}";
            string summary = node is GroupNode ? "" : string.Join("  ", GraphEditor.Fields(node)
                .Where(f => f.Value.Length > 0).Select(f => $"{f.Name}={f.Value}"));
            var vm = NodeVmFactory.Create(node, title, summary, node.Id == _graph.Entry, NodeValidationError(issues, node.Id));
            if (node is ShapeNode)
            {
                vm.PickShapeAreaCommand = new RelayCommand(_ => ShapeAreaPickRequested?.Invoke(node.Id));
                vm.PickShapeLinksCommand = new RelayCommand(_ => ShapeLinksPickRequested?.Invoke(node.Id));
                vm.FinishShapeLinksCommand = new RelayCommand(_ => ShapeLinksFinishRequested?.Invoke(node.Id));
                vm.CancelShapePickCommand = new RelayCommand(_ => ShapePickCancelRequested?.Invoke(node.Id));
                vm.PickShapeFromListCommand = new RelayCommand(_ => ShapeListPickRequested?.Invoke(node.Id));
                vm.PickShapeFromListCommand = new RelayCommand(_ => ShapeListPickRequested?.Invoke(node.Id));
            }
            if (node is not (PropertyNode or MathNode or LogicNode or BaselineNode or SENode or CantNode))
                vm.Inputs.Add(new ConnectorVm { Node = vm, Pin = "in", Title = node.Id == _graph.Entry ? "in (entry)" : "in" });

            IEnumerable<string> dataInputNames = (node switch
            {
                PointNode point => GraphEditor.NumericInputFields.Where(field => GraphEditor.Fields(point).Any(item => item.Name == field)),
                PropertyNode property => property.Property switch
                {
                    "DistanceTo" or "SlopeTo" => new[] { "Element", "OtherPoint" },
                    "MaxInterceptY" or "MinInterceptY" => new[] { "Element", "Slope" },
                    "HasIntersection" => new[] { "Element", "OtherLink" },
                    _ => new[] { "Element" }
                },
                MathNode => new[] { "A", "B" },
                LogicNode logic => logic.Operation == "Not" ? new[] { "A" } : new[] { "A", "B" },
                BranchNode => new[] { "Condition" },
                _ => Array.Empty<string>()
            }).Concat(GraphEditor.Fields(node).Select(field => field.Name)
                .Where(field => GraphEditor.IsGeometryReferenceInput(node, field)))
                .Distinct(StringComparer.Ordinal);
            foreach (string input in dataInputNames)
            {
                IEnumerable<string> inputSlots = input == "Links" && (node is OffsetGeometryNode or LoopGeometryNode)
                    ? GraphEditor.LinkInputSlots(node)
                    : [input];
                foreach (string inputSlot in inputSlots)
                {
                var connector = new ConnectorVm
                {
                    Node = vm,
                    Pin = $"data:{inputSlot}",
                    Field = inputSlot,
                    IsValuePort = true,
                    DataType = GraphEditor.InputType(node, inputSlot)!.Value,
                    Title = input,
                    IsConnected = node is PointNode pointNode
                        ? pointNode.ValueInputs?.ContainsKey(inputSlot) == true
                        : GraphEditor.HasDataInputConnection(node, inputSlot)
                };
                vm.DataInputs[inputSlot] = connector;
                if (node is PropertyNode) vm.Inputs.Add(connector);
                }
            }

            foreach (var pin in GraphEditor.Pins(node))
                vm.Outputs.Add(new ConnectorVm
                {
                    Node = vm,
                    Pin = pin,
                    Title = node is LayoutModeNode ? pin switch
                    {
                        "layout" => "Layout",
                        "normal" => "Not layout",
                        _ => pin
                    } : pin
                });
            if (node is SetNode set)
                vm.Outputs.Add(new ConnectorVm { Node = vm, Pin = "value", Title = $"Value: {set.Variable}", IsValuePort = true, DataType = DataType.Number });
            if (node is PointNode pointOutput)
                vm.Outputs.Add(new ConnectorVm { Node = vm, Pin = PointNode.PointOutputPin, Title = $"Point [{GraphEditor.PointOutputId(pointOutput)}]", IsValuePort = true, DataType = DataType.Element });
            if (node is PointNode pointWithLink && GraphEditor.HasPointFrom(pointWithLink) &&
                (pointWithLink.LinkCode != null || pointWithLink is AuxiliaryPointNode { AddLink: true }))
                vm.Outputs.Add(new ConnectorVm
                {
                    Node = vm,
                    Pin = PointNode.LinkOutputPin,
                    Title = $"Link [{GeneratedLinkId(node)}]",
                    IsValuePort = true,
                    DataType = DataType.Element
                });
            if (node is LinkNode && node is not (LoopGeometryNode or OffsetGeometryNode))
                vm.Outputs.Add(new ConnectorVm
                {
                    Node = vm,
                    Pin = PointNode.LinkOutputPin,
                    Title = $"Link [{GeneratedLinkId(node)}]",
                    IsValuePort = true,
                    DataType = DataType.Element
                });
            if (node is LoopGeometryNode)
            {
                vm.Outputs.Add(new ConnectorVm
                {
                    Node = vm,
                    Pin = LoopGeometryNode.LinksOutputPin,
                    Title = "Links",
                    IsValuePort = true,
                    DataType = DataType.Element
                });
                vm.Outputs.Add(new ConnectorVm
                {
                    Node = vm,
                    Pin = LoopGeometryNode.LastPointOutputPin,
                    Title = "Last Point",
                    IsValuePort = true,
                    DataType = DataType.Element
                });
            }
            if (node is OffsetGeometryNode)
                vm.Outputs.Add(new ConnectorVm
                {
                    Node = vm,
                    Pin = OffsetGeometryNode.LinksOutputPin,
                    Title = "Links",
                    IsValuePort = true,
                    DataType = DataType.Element
                });
            if (node is PropertyNode propertyOutput)
                vm.Outputs.Add(new ConnectorVm
                {
                    Node = vm,
                    Pin = "data:Value",
                    Title = propertyOutput.Property,
                    IsValuePort = true,
                    DataType = GraphEditor.OutputType(node)!.Value
                });
            if (node is BaselineNode baselineOutput)
            {
                foreach (string property in BaselineNode.Properties)
                    vm.Outputs.Add(new ConnectorVm
                    {
                        Node = vm,
                        Pin = BaselineNode.OutputPin(property),
                        Title = property,
                        IsValuePort = true,
                        DataType = DataType.Number
                    });
                if (baselineOutput.Property != null)
                    vm.Outputs.Add(new ConnectorVm
                    {
                        Node = vm,
                        Pin = "data:Value",
                        Title = baselineOutput.Property,
                        IsValuePort = true,
                        DataType = DataType.Number
                    });
            }
            if (node is SENode)
                foreach (var (property, type) in SENode.OutputProperties)
                    vm.Outputs.Add(new ConnectorVm
                    {
                        Node = vm,
                        Pin = SENode.OutputPin(property),
                        Title = property,
                        IsValuePort = true,
                        DataType = type
                    });
            if (node is CantNode)
                foreach (var (property, type) in CantNode.OutputProperties)
                    vm.Outputs.Add(new ConnectorVm
                    {
                        Node = vm,
                        Pin = CantNode.OutputPin(property),
                        Title = property,
                        IsValuePort = true,
                        DataType = type
                    });
            if (node is MathNode or LogicNode)
                vm.Outputs.Add(new ConnectorVm
                {
                    Node = vm,
                    Pin = "data:Value",
                    Title = "Value",
                    IsValuePort = true,
                    DataType = GraphEditor.OutputType(node)!.Value
                });

            vm.Location = location;
            //vm.Moved = n => { _graph = GraphEditor.Move(_graph, n.Id, n.Location.X, n.Location.Y); Commit(); if (!_loading) _changed(_root, false); };
            vm.Moved = n => { _graph = GraphEditor.Move(_graph, n.Id, n.Location.X, n.Location.Y); Commit(); if (!_loading) _changed(_root, false); };
            PopulateFields(vm.Fields, node, vm);
            Nodes.Add(vm);
        }

        var byId = Nodes
            .GroupBy(n => n.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var node in _graph.Nodes)
            foreach (var pin in GraphEditor.Pins(node))
            {
                string? target = GraphEditor.GetPin(node, pin);
                if (string.IsNullOrEmpty(target) || !byId.TryGetValue(target, out var to)) continue;
                if (!byId.TryGetValue(node.Id, out var sourceNode)) continue;

                var from = sourceNode.Outputs.FirstOrDefault(c => c.Pin == pin);
                if (from == null) continue;
                from.IsConnected = true;
                to.Inputs[0].IsConnected = true;
                Connections.Add(CreateConnection(from, to.Inputs[0]));
            }

        foreach (var point in _graph.Nodes.OfType<PointNode>())
            if (point.ValueInputs is { } valueInputs && byId.TryGetValue(point.Id, out var targetNode))
                foreach (var (field, sourceId) in valueInputs)
                {
                    if (!byId.TryGetValue(sourceId, out var sourceNode)) continue;
                    string? outputPin = point.ValueInputPorts?.GetValueOrDefault(field);
                    Node? sourceModel = _graph.Nodes.FirstOrDefault(candidate =>
                        string.Equals(candidate.Id, sourceId, StringComparison.OrdinalIgnoreCase));
                    if (outputPin == null && sourceModel is BaselineNode { Property: not null })
                        outputPin = "data:Value";
                    var source = outputPin != null
                        ? sourceNode.Outputs.FirstOrDefault(connector => connector.IsValuePort && connector.Pin == outputPin)
                        : sourceModel is SENode or CantNode or BaselineNode
                            ? null
                            : sourceNode.Outputs.FirstOrDefault(connector => connector.IsValuePort && connector.DataType == DataType.Number);
                    var target = targetNode.DataInputs.GetValueOrDefault(field);
                    if (source == null || target == null) continue;
                    source.IsConnected = true;
                    target.IsConnected = true;
                    Connections.Add(CreateConnection(source, target));
                }

        foreach (var node in _graph.Nodes.Where(node => GraphEditor.DataInputEdges(node).Any()))
            if (byId.TryGetValue(node.Id, out var targetNode))
                foreach (var (input, sourceId, dataOutputPort) in GraphEditor.DataInputEdges(node))
                {
                    if (!byId.TryGetValue(sourceId, out var sourceNode)) continue;
                    string? outputPin = dataOutputPort;
                    Node? sourceModel = _graph.Nodes.FirstOrDefault(candidate =>
                        string.Equals(candidate.Id, sourceId, StringComparison.OrdinalIgnoreCase));
                    if (outputPin == null && sourceModel is BaselineNode { Property: not null })
                        outputPin = "data:Value";
                    var source = outputPin == null
                        ? sourceNode.Outputs.FirstOrDefault(connector => connector.IsValuePort)
                        : sourceNode.Outputs.FirstOrDefault(connector => connector.IsValuePort && connector.Pin == outputPin);
                    var target = targetNode.DataInputs.GetValueOrDefault(GraphEditor.DataInputConnectorKey(node, input));
                    if (source == null || target == null) continue;
                    source.IsConnected = true;
                    target.IsConnected = true;
                    Connections.Add(CreateConnection(source, target));
                }

        // Data wires that cross a group border end on the group node.
        var crossOwner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var crossAll = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
        foreach (var top in _graph.Nodes)
            foreach (var inside in GraphEditor.AllNodes(new[] { top }))
            {
                crossOwner.TryAdd(inside.Id, top.Id);
                crossAll.TryAdd(inside.Id, inside);
            }
        var crossPins = new Dictionary<string, ConnectorVm>(StringComparer.Ordinal);
        foreach (var consumer in GraphEditor.AllNodes(_graph.Nodes).ToList())
        {
            var crossEdges = new List<(string Input, string Source, string? Port)>();
            if (consumer is PointNode crossPoint && crossPoint.ValueInputs != null)
                crossEdges.AddRange(crossPoint.ValueInputs.Select(e =>
                {
                    string? port = crossPoint.ValueInputPorts?.GetValueOrDefault(e.Key);
                    if (port == null && crossAll.TryGetValue(e.Value, out Node? source) && source is BaselineNode { Property: not null })
                        port = "data:Value";
                    return (e.Key, e.Value, port);
                }));
            crossEdges.AddRange(GraphEditor.DataInputEdges(consumer).Select(edge =>
            {
                string? port = edge.OutputPort;
                if (port == null && crossAll.TryGetValue(edge.SourceId, out Node? source) && source is BaselineNode { Property: not null })
                    port = "data:Value";
                return (edge.Input, edge.SourceId, port);
            }));

            foreach (var (input, sourceId, port) in crossEdges)
            {
                if (!crossOwner.TryGetValue(consumer.Id, out string? consumerTop) ||
                    !crossOwner.TryGetValue(sourceId, out string? sourceTop)) continue;
                bool consumerHidden = !string.Equals(consumerTop, consumer.Id, StringComparison.OrdinalIgnoreCase);
                bool sourceHidden = !string.Equals(sourceTop, sourceId, StringComparison.OrdinalIgnoreCase);
                if (!consumerHidden && !sourceHidden) continue; // drawn above
                if (string.Equals(consumerTop, sourceTop, StringComparison.OrdinalIgnoreCase)) continue; // inside one group
                if (!byId.TryGetValue(consumerTop, out var crossConsumerVm) || !byId.TryGetValue(sourceTop, out var crossSourceVm)) continue;

                ConnectorVm? crossSource;
                if (!sourceHidden)
                    crossSource = crossSourceVm.Outputs.FirstOrDefault(c => c.IsValuePort && (port == null || c.Pin == port));
                else
                {
                    string outKey = $"o:{sourceTop}:{sourceId}:{port}";
                    if (!crossPins.TryGetValue(outKey, out crossSource))
                    {
                        crossSource = new ConnectorVm
                        {
                            Node = crossSourceVm,
                            Pin = $"data:{sourceId}" + (port == null ? "" : ":" + port),
                            Title = port == null ? sourceId : $"{sourceId} ({port.Replace("data:", "")})",
                            IsValuePort = true,
                            DataType = GraphEditor.OutputType(crossAll[sourceId], port) ?? DataType.Number
                        };
                        crossSourceVm.Outputs.Add(crossSource);
                        crossPins[outKey] = crossSource;
                    }
                }
                ConnectorVm? crossTarget;
                if (!consumerHidden)
                    crossTarget = crossConsumerVm.DataInputs.GetValueOrDefault(input);
                else
                {
                    string inKey = $"i:{consumerTop}:{consumer.Id}:{input}";
                    if (!crossPins.TryGetValue(inKey, out crossTarget))
                    {
                        crossTarget = new ConnectorVm
                        {
                            Node = crossConsumerVm,
                            Pin = $"data:{consumer.Id}.{input}",
                            Field = $"{consumer.Id}.{input}",
                            Title = $"{consumer.Id}.{input}",
                            IsValuePort = true,
                            DataType = GraphEditor.InputType(consumer, input) ?? DataType.Number
                        };
                        crossConsumerVm.Inputs.Add(crossTarget);
                        crossPins[inKey] = crossTarget;
                    }
                }
                if (crossSource == null || crossTarget == null) continue;

                crossSource.IsConnected = true;
                crossTarget.IsConnected = true;
                string crossConsumerId = consumer.Id, crossInput = input;
                Connections.Add(new ConnectionVm
                {
                    Source = crossSource,
                    Target = crossTarget,
                    IsValue = true,
                    DisconnectCommand = new RelayCommand(_ => Edit(g => GraphEditor.DisconnectDataConnectionDeep(
                        g, crossConsumerId, crossInput, sourceId, port)))
                });
            }
        }

        // Exec pins of grouped nodes that point outside the group: one exit pin on the group node each.
        foreach (var exitGroup in _graph.Nodes.OfType<GroupNode>())
        {
            if (!byId.TryGetValue(exitGroup.Id, out var exitGroupVm)) continue;
            foreach (var inner in GraphEditor.AllNodes(exitGroup.Nodes).Where(n => n is not GroupNode).ToList())
                foreach (string exitPin in GraphEditor.Pins(inner))
                {
                    string? exitTarget = GraphEditor.GetPin(inner, exitPin);
                    if (string.IsNullOrEmpty(exitTarget) || !crossOwner.TryGetValue(exitTarget, out string? exitTargetTop) ||
                        string.Equals(exitTargetTop, exitGroup.Id, StringComparison.OrdinalIgnoreCase) ||
                        !byId.TryGetValue(exitTargetTop, out var exitTargetVm)) continue;

                    var exitConnector = new ConnectorVm
                    {
                        Node = exitGroupVm,
                        Pin = $"exit:{inner.Id}:{exitPin}",
                        Title = $"{inner.Id} {exitPin}",
                        IsConnected = true
                    };
                    exitGroupVm.Outputs.Add(exitConnector);
                    exitTargetVm.Inputs[0].IsConnected = true;
                    string exitInnerId = inner.Id, exitInnerPin = exitPin;
                    Connections.Add(new ConnectionVm
                    {
                        Source = exitConnector,
                        Target = exitTargetVm.Inputs[0],
                        DisconnectCommand = new RelayCommand(_ => Edit(g => GraphEditor.DisconnectDeep(g, exitInnerId, exitInnerPin)))
                    });
                }
        }

        _loading = false;
        OnError();
    }

    public void SetSelectedField(string field, string value)
    {
        if (Selected != null) Edit(g => GraphEditor.SetField(g, Selected.Id, field, value));
    }

    public bool ApplyShapeBoundary(string nodeId, IReadOnlyList<string> linkIds) =>
        //Edit(g => GraphEditor.SetShapeBoundary(g, nodeId, linkIds));
        Edit(g => GraphEditor.SetShapeBoundary(g, nodeId, linkIds), wholeGraph: true);

    public bool ApplyLinkList(string nodeId, string field, IReadOnlyList<string> linkIds) =>
        Edit(g => GraphEditor.SetField(g, nodeId, field, string.Join(",", linkIds)), wholeGraph: true);

    private void RebuildParameters()
    {
        string? selectedName = _selectedParameterName ?? _selectedParameter?.Name;
        _rebuildingParameterRows = true;
        Parameters.Clear();
        foreach (var p in _graph.Parameters)
        {
            string name = p.Name;
            var vm = new ParamVm
            {
                Name = name,
                DefaultText = ParamVm.FormatDefault(p),
                BuiltInEnumValues = p.Choices?.Select(choice => choice.Name).ToArray() ?? [],
                DefaultEnumText = p.Choices?.FirstOrDefault(choice => choice.Value == p.Default)?.Name ?? "",
                Direction = p.Direction,
                Type = p.Type,
                DisplayText = p.Display ?? "",
                ChoicesText = p.Choices == null ? "" : string.Join(", ", p.Choices.Select(c => $"{c.Name}={c.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}")),
                Change = (n, f) => Edit(g => GraphEditor.EditParameter(g, n, f)),
                Rename = (old, @new) => Edit(g => GraphEditor.SetParameter(g, old, @new, g.Parameters.First(x => x.Name == old).Default)),
                Default = (n, text) =>
                {
                    void ApplyDefault() => Edit(g => g.Parameters.First(x => x.Name == n).Type == ParamType.String
                        ? GraphEditor.EditParameter(g, n, p => p with { Text = text })
                        : GraphEditor.SetParameter(g, n, n, ParseNumber(text)));

                    if (string.Equals(n, "Side", StringComparison.OrdinalIgnoreCase))
                        Application.Current.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(ApplyDefault));
                    else
                        ApplyDefault();
                }
            };
            Parameters.Add(vm);
        }
        _selectedParameter = selectedName == null
            ? null
            : Parameters.FirstOrDefault(parameter => string.Equals(parameter.Name, selectedName, StringComparison.Ordinal));
        _selectedParameterName = _selectedParameter?.Name;
        Notify(nameof(SelectedParameter));
        _rebuildingParameterRows = false;
    }

    private void RebuildTargetParameters()
    {
        string? selectedName = _selectedTargetParameterName ?? _selectedTargetParameter?.Name;
        _rebuildingTargetRows = true;
        TargetParameters.Clear();
        foreach (var target in _graph.TargetParameters)
        {
            string name = target.Name;
            TargetParameters.Add(new TargetParameterVm
            {
                Name = name,
                DisplayName = target.DisplayName,
                Type = target.Type,
                Direction = target.Direction,
                Value = target.Value,
                IsEnabled = target.IsEnabled,
                Rename = (old, updated) => Edit(g => GraphEditor.EditTarget(g, old, parameter => parameter with { Name = updated.Trim() })),
                DisplayNameChanged = (n, displayName) => Edit(g => GraphEditor.EditTarget(g, n, parameter => parameter with { DisplayName = displayName })),
                DirectionChanged = (n, direction) => Edit(g => GraphEditor.EditTarget(g, n, parameter => parameter with { Direction = direction })),
                ValueChanged = (n, value) => UpdateTarget(n, parameter => GraphEditor.SetTargetValue(parameter, value)),
                InvalidValueText = (n, text) => UpdateTarget(n, parameter => GraphEditor.SetTargetValue(parameter, ParseNumber(text))),
                EnabledChanged = (n, enabled) => UpdateTarget(n, parameter => parameter with { IsEnabled = enabled }),
                TypeChanged = (n, type) => Edit(g => GraphEditor.EditTarget(g, n, parameter => parameter with { Type = type }))
            });
        }
        _selectedTargetParameter = selectedName == null
            ? null
            : TargetParameters.FirstOrDefault(target => string.Equals(target.Name, selectedName, StringComparison.OrdinalIgnoreCase));
        _selectedTargetParameterName = _selectedTargetParameter?.Name;
        Notify(nameof(SelectedTargetParameter));
        _rebuildingTargetRows = false;
    }

    private bool AddParameter(bool insertBeforeSelection)
    {
        string name = GraphEditor.NewParameterName(_graph);
        int selectedIndex = insertBeforeSelection && SelectedParameter != null
            ? _graph.Parameters.FindIndex(parameter => string.Equals(parameter.Name, SelectedParameter.Name, StringComparison.Ordinal))
            : -1;
        if (selectedIndex == 0 && SelectedParameter?.IsSide == true) selectedIndex = 1;
        bool changed = Edit(graph =>
        {
            Graph updated = GraphEditor.AddParameter(graph, name);
            var parameters = updated.Parameters.ToList();
            Parameter added = parameters[^1];
            parameters.RemoveAt(parameters.Count - 1);
            parameters.Insert(selectedIndex < 0 ? parameters.Count : Math.Min(selectedIndex, parameters.Count), added);
            return updated with { Parameters = parameters };
        });
        if (changed) SelectParameter(name);
        return changed;
    }

    private void DeleteSelectedParameter()
    {
        if (SelectedParameter is not { CanEditDefinition: true } selected) return;
        int index = _graph.Parameters.FindIndex(parameter => string.Equals(parameter.Name, selected.Name, StringComparison.Ordinal));
        string? nextSelection = _graph.Parameters.Skip(index + 1).Select(parameter => parameter.Name).FirstOrDefault()
            ?? _graph.Parameters.ElementAtOrDefault(index - 1)?.Name;
        if (Edit(graph => GraphEditor.RemoveParameter(graph, selected.Name))) SelectParameter(nextSelection);
    }

    public void MoveParameterTo(string name, int insertionIndex)
    {
        int index = _graph.Parameters.FindIndex(parameter => string.Equals(parameter.Name, name, StringComparison.Ordinal));
        if (index < 0 || string.Equals(name, "Side", StringComparison.OrdinalIgnoreCase)) return;
        int destination = insertionIndex > index ? insertionIndex - 1 : insertionIndex;
        destination = Math.Clamp(destination, 1, _graph.Parameters.Count - 1);
        if (destination == index) return;
        Edit(graph =>
        {
            var parameters = graph.Parameters.ToList();
            Parameter moved = parameters[index];
            parameters.RemoveAt(index);
            parameters.Insert(destination, moved);
            return graph with { Parameters = parameters };
        });
        SelectParameter(name);
    }

    private void SelectParameter(string? name)
    {
        _selectedParameterName = name;
        SelectedParameter = name == null
            ? null
            : Parameters.FirstOrDefault(parameter => string.Equals(parameter.Name, name, StringComparison.Ordinal));
    }

    private bool AddTarget(bool insertBeforeSelection)
    {
        string name = GraphEditor.NewTargetName(_graph);
        int selectedIndex = insertBeforeSelection && SelectedTargetParameter != null
            ? _graph.TargetParameters.FindIndex(target => string.Equals(target.Name, SelectedTargetParameter.Name, StringComparison.OrdinalIgnoreCase))
            : -1;
        bool changed = Edit(graph =>
        {
            Graph updated = GraphEditor.AddTarget(graph, name);
            var targets = updated.TargetParameters.ToList();
            TargetParameter added = targets[^1];
            targets.RemoveAt(targets.Count - 1);
            targets.Insert(selectedIndex < 0 ? targets.Count : Math.Min(selectedIndex, targets.Count), added);
            return updated with { TargetParameters = targets };
        });
        if (changed) SelectTargetParameter(name);
        return changed;
    }

    private void DeleteSelectedTarget()
    {
        if (SelectedTargetParameter is not { } selected) return;
        DeleteTarget(selected.Name);
    }

    public bool DeleteTarget(string name)
    {
        int index = _graph.TargetParameters.FindIndex(target => string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        string? nextSelection = _graph.TargetParameters.Skip(index + 1).Select(target => target.Name).FirstOrDefault()
            ?? _graph.TargetParameters.ElementAtOrDefault(index - 1)?.Name;
        string? selectedName = SelectedTargetParameter?.Name;
        if (!Edit(graph => GraphEditor.RemoveTarget(graph, name))) return false;
        SelectTargetParameter(string.Equals(selectedName, name, StringComparison.OrdinalIgnoreCase) ? nextSelection : selectedName);
        return true;
    }

    public void MoveTargetTo(string name, int insertionIndex)
    {
        int index = _graph.TargetParameters.FindIndex(target => string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        int destination = insertionIndex > index ? insertionIndex - 1 : insertionIndex;
        destination = Math.Clamp(destination, 0, _graph.TargetParameters.Count - 1);
        if (destination == index) return;
        Edit(graph =>
        {
            var targets = graph.TargetParameters.ToList();
            TargetParameter moved = targets[index];
            targets.RemoveAt(index);
            targets.Insert(destination, moved);
            return graph with { TargetParameters = targets };
        });
        SelectTargetParameter(name);
    }

    public void ToggleSurfaceEditMode()
    {
        if (_isSurfaceEditMode)
        {
            SetSurfaceEditMode(false);
            return;
        }

        if (IsLayoutMode || SelectedTargetParameter?.Type != TargetParameterType.Surface) return;
        _editingSurfaceName = SelectedTargetParameter.Name;
        SetSurfaceEditMode(true);
    }

    public Guid? AddSurfaceVertex(double x, double y)
    {
        if (!TryGetEditingSurface(out string name) || !double.IsFinite(x) || !double.IsFinite(y)) return null;
        var vertex = new SurfaceVertex(Guid.NewGuid(), x, y);
        return UpdateTarget(name, target => target with
        {
            SurfaceVertices = (target.SurfaceVertices ?? []).Append(vertex).OrderBy(point => point.X).ToList()
        }) ? vertex.Id : null;
    }

    public bool MoveSurfaceVertex(string targetName, Guid vertexId, double x, double y)
    {
        if (!TryGetEditingSurface(out string name) ||
            !string.Equals(name, targetName, StringComparison.OrdinalIgnoreCase) ||
            !double.IsFinite(x) || !double.IsFinite(y)) return false;

        return UpdateTarget(name, target =>
        {
            var vertices = (target.SurfaceVertices ?? []).ToList();
            int index = vertices.FindIndex(vertex => vertex.Id == vertexId);
            if (index < 0 || (vertices[index].X == x && vertices[index].Y == y)) return target;
            vertices[index] = vertices[index] with { X = x, Y = y };
            return target with { SurfaceVertices = vertices.OrderBy(point => point.X).ToList() };
        }, save: false);
    }

    public bool RemoveSurfaceVertex(Guid vertexId)
    {
        if (!TryGetEditingSurface(out string name)) return false;
        return UpdateTarget(name, target => target with
        {
            SurfaceVertices = (target.SurfaceVertices ?? []).Where(vertex => vertex.Id != vertexId).ToList()
        });
    }

    public void CommitSurfaceEdits() => _changed(Commit(), true);

    public bool MoveTargetGuide(string name, double value)
    {
        if (!double.IsFinite(value)) return false;
        double newValue = Math.Round(value, 3);
        return UpdateTarget(name, target =>
            GraphEditor.SetTargetValue(target, newValue), save: false);
    }

    public void CommitTargetGuideEdits() => _changed(Commit(), true);

    private bool TryGetEditingSurface(out string name)
    {
        name = _editingSurfaceName ?? string.Empty;
        return _isSurfaceEditMode && name.Length > 0;
    }

    private void SetSurfaceEditMode(bool enabled)
    {
        if (_isSurfaceEditMode == enabled) return;
        _isSurfaceEditMode = enabled;
        if (!enabled) _editingSurfaceName = null;
        Notify(nameof(IsSurfaceEditMode));
        Notify(nameof(CanEditSurface));
        Notify(nameof(SurfaceEditButtonText));
    }

    private void SelectTargetParameter(string? name)
    {
        _selectedTargetParameterName = name;
        SelectedTargetParameter = name == null
            ? null
            : TargetParameters.FirstOrDefault(target => string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private bool UpdateTarget(string name, Func<TargetParameter, TargetParameter> change, bool save = true)
    {
        try
        {
            TargetParameter current = _graph.TargetParameters.First(target => string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase));
            TargetParameter updated = change(current);
            if (updated == current) return false;
            _graph = GraphEditor.EditTarget(_graph, name, _ => updated);
            double persistedValue = _graph.TargetParameters.First(target => string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase)).Value;
            TargetParameters.FirstOrDefault(target => string.Equals(target.Name, name, StringComparison.OrdinalIgnoreCase))
                ?.RefreshValue(persistedValue);
            Error = "";
            Graph updatedGraph = Commit();
            var issues = ValidateGraph();
            RefreshNodeValidationErrors(issues);
            OnError();
            _changed(updatedGraph, save);
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            OnError();
            RebuildTargetParameters();
            return false;
        }
    }

    private static double ParseNumber(string text) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
            ? v : throw new FormatException($"'{text}' is not a number");

    private void LoadFields()
    {
        Fields.Clear();
        SelectedPins.Clear();
        var node = _graph.Nodes.FirstOrDefault(n => n.Id == _selected?.Id);
        if (node == null) return;

        PopulateFields(Fields, node, null);
        var selectedPins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pin in GraphEditor.Pins(node))
            if (!string.IsNullOrEmpty(GraphEditor.GetPin(node, pin)) && selectedPins.Add(pin))
                SelectedPins.Add(pin);
    }

    private void PopulateFields(ObservableCollection<FieldVm> destination, Node node, NodeVm? nodeVm = null)
    {
        foreach (var (name, value) in GraphEditor.Fields(node))
        {
            bool isReference = GraphEditor.IsGeometryReferenceInput(node, name) || node switch
            {
                AuxiliaryCurveNode or CurveNode => name is "StartPoint" or "CenterPoint" or "ArcPoint" or "EndPoint",
                AuxiliarySurfaceLinkNode or SurfaceLinkNode => false,
                AuxiliaryIntersectionNode or IntersectionPointNode => name is "Link1" or "Link2" or "Link" or "Point" or "Point1" or "Point2",
                AuxiliaryMarkPointNode => name == "From",
                PointNode => name == "From",
                LinkNode => name is "Start" or "End",
                CallNode => name == "At",
                _ => false
            };
            if (node is OffsetGeometryNode or LoopGeometryNode && name == "Links") isReference = false;
            bool isPointReference = (node is AuxiliaryCurveNode or CurveNode) && name is "StartPoint" or "CenterPoint" or "ArcPoint" or "EndPoint"
                || (node is AuxiliaryIntersectionNode or IntersectionPointNode) && name is "Point" or "Point1" or "Point2"
                || node is PointNode && name is "From" or "ReferencePoint" or "DestinationPoint";
            bool isOriginReference = isPointReference || node is LinkNode && name is "Start" or "End";
            isReference |= isPointReference;
            IReadOnlyList<string> options = (node is AuxiliaryIntersectionNode or IntersectionPointNode) && name is "Link1" or "Link2" or "Link"
                ? LinkOptions(node.Id)
                : node is DaylightRoundingNode && name == "DaylightLink"
                ? LinkOptions(node.Id)
                : isReference
                ? PointOptions(node.Id, isOriginReference)
                : (node is AuxiliaryCurveNode or CurveNode) && name == "CreationType"
                    ? AuxiliaryCurveNode.CreationTypes
                : (node is AuxiliaryIntersectionNode or IntersectionPointNode) && name == "IntersectionType"
                    ? AuxiliaryIntersectionNode.IntersectionTypes
                : (node is AuxiliarySurfaceLinkNode or SurfaceLinkNode) && name is "SurfaceTarget" or "StartOffsetTarget" or "EndOffsetTarget"
                    ? TargetOptions(name)
                : node is DaylightRoundingNode && name == "SurfaceTarget"
                    ? TargetOptions(name)
                : node is DaylightRoundingNode && name == "RoundOption"
                    ? DaylightRoundingNode.RoundOptions
                : node is DaylightRoundingNode && name == "RoundBy"
                    ? DaylightRoundingNode.RoundByOptions
                : node is FilletArcNode && name == "RoundBy"
                    ? FilletArcNode.RoundByOptions
                : node is LoopGeometryNode && name == "SurfaceTarget"
                    ? TargetOptions(name)
                : node is PointNode && name == "GeometryType"
                    ? PointNode.GeometryTypes.ToList()
                : node is PointNode && name is "SurfaceTarget" or "OffsetTarget" or "ElevationTarget"
                    ? TargetOptions(name)
                : node is PointNode && name == "Superelevation"
                    ? PointNode.SuperelevationTypes.ToList()
                : node is PropertyNode propertyNode && name == "Property"
                    //? PropertyNode.PropertiesFor(_graph.Nodes.FirstOrDefault(candidate =>
                    ? PropertyNode.PropertiesFor(GraphEditor.Flatten(_root).Nodes.FirstOrDefault(candidate =>
                        string.Equals(candidate.Id, propertyNode.DataInputs?.GetValueOrDefault("Element"), StringComparison.OrdinalIgnoreCase)),
                        propertyNode.DataInputPorts?.GetValueOrDefault("Element")).ToList()
                : node is MathNode && name == "Operation"
                    ? MathNode.Operations.ToList()
                : node is LogicNode && name == "Operation"
                    ? LogicNode.Operations.ToList()
                : Array.Empty<string>();
            bool isTarget = node is PointNode && name is "SurfaceTarget" or "OffsetTarget" or "ElevationTarget"
                || (node is AuxiliarySurfaceLinkNode or SurfaceLinkNode) && name is "SurfaceTarget" or "StartOffsetTarget" or "EndOffsetTarget"
                || node is DaylightRoundingNode && name == "SurfaceTarget"
                || node is LoopGeometryNode && name == "SurfaceTarget";
            string displayValue = isOriginReference && value.Length == 0 ? "Origin"
                : isTarget && value.Length == 0 ? "None" : value;
            if (name == "Links" && node is (OffsetGeometryNode or LoopGeometryNode or ShapeNode))
            {
                displayValue = ConnectedLinkDisplayValue(node, value);
            }
            bool isLinkCode = node is PointNode && name == "LinkCode" || node is AuxiliaryPointNode && name == "AddLink";
            bool canToggleLink = isLinkCode && node is PointNode point && GraphEditor.HasPointFrom(point);
            bool isBoolean = node is PointNode && name is "ReverseAngleReference" or "ReverseSlopeDirection"
                || (node is AuxiliaryIntersectionNode or IntersectionPointNode) && (name.StartsWith("Extend", StringComparison.Ordinal) || name is "ReverseSlope" or "ReverseSlope1" or "ReverseSlope2")
                || node is PropertyNode && name is "ExtendLink1" or "ExtendLink2";
            string? labelOverride = node is PointNode pointNode ? (name, pointNode.GeometryType) switch
            {
                ("OffsetTarget", _) => "Offset",
                ("ElevationTarget", _) => "Elev.",
                ("Superelevation", _) => "Super",
                _ => null
            } : null;
            IReadOnlyList<ConnectorVm> inputConnectors = nodeVm == null
                ? Array.Empty<ConnectorVm>()
                : nodeVm.DataInputs.Values
                    .Where(connector => connector.Field == name || name == "Links" && GraphEditor.IsMultiLinkInput(node, connector.Field))
                    .ToList();
            bool isInputConnected = node is PointNode pointWithInputs && pointWithInputs.ValueInputs?.ContainsKey(name) == true ||
                (name != "Links" || node is not (OffsetGeometryNode or LoopGeometryNode)) && node.DataInputs?.ContainsKey(name) == true;
            Action? openLinkPicker = (node is OffsetGeometryNode or LoopGeometryNode) && name == "Links"
                ? () => LinkListPickRequested?.Invoke(node.Id, name)
                : null;
            destination.Add(new FieldVm(name, displayValue, (field, text) =>
            {
                string id = node.Id;
                Edit(g => GraphEditor.SetField(g, id, field, text is "Origin" or "None" ? "" : text));
            },
            //(text, caret, force) => Completion.Suggest(_graph, node.Id, name, text, caret, force), isReference, options,
            (text, caret, force) => Completion.Suggest(GraphEditor.Flatten(_root), node.Id, name, text, caret, force), isReference, options,
            isLinkCode, canToggleLink, enabled =>
            {
                string id = node.Id;
                Edit(g => node is AuxiliaryPointNode
                    ? GraphEditor.SetField(g, id, "AddLink", enabled.ToString())
                    : GraphEditor.SetPointLinkEnabled(g, id, enabled));
            }, isBoolean, bool.TryParse(value, out bool boolValue) && boolValue, enabled =>
            {
                string id = node.Id;
                Edit(g => GraphEditor.SetField(g, id, name, enabled.ToString()));
            }, labelOverride, node is AuxiliaryPointNode auxiliaryPoint ? auxiliaryPoint.AddLink
                : node is PointNode pointWithLink && pointWithLink.LinkCode != null,
                inputConnectors, isInputConnected, openLinkPicker));
        }
    }

    private IReadOnlyList<string> TargetOptions(string field)
    {
        TargetParameterType expectedType = field switch
        {
            "OffsetTarget" or "StartOffsetTarget" or "EndOffsetTarget" => TargetParameterType.Offset,
            "ElevationTarget" => TargetParameterType.Elevation,
            _ => TargetParameterType.Surface
        };
        IEnumerable<string> names = _root.TargetParameters.Where(target => target.Type == expectedType).Select(target => target.Name);
        return new[] { "None" }.Concat(names).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private IReadOnlyList<string> LinkOptions(string nodeId)
        => GraphEditor.IntersectionLinkOptions(_root, nodeId, _executionTrace);

    private IReadOnlyList<string> PointOptions(string nodeId, bool includeOrigin = true)
        => GraphEditor.PointReferenceOptions(_root, nodeId, _executionTrace, includeOrigin);

    private string GeneratedLinkId(Node node)
    {
        if (node is PointNode { LinkCode: not null } point) return point.LinkId ?? point.Id;
        if (node is SurfaceLinkNode surfaceLink) return surfaceLink.LinkId ?? surfaceLink.Id;
        if (node is CurveNode curve) return curve.LinkId ?? curve.Id;
        if (node is FilletArcNode fillet) return fillet.LinkId ?? fillet.Id;
        if (node is OffsetGeometryNode offset) return offset.LinkId ?? offset.Id;
        if (node is LoopGeometryNode loop) return loop.LinkId ?? loop.Id;
        if (node is DaylightRoundingNode daylightRounding) return daylightRounding.LinkId ?? daylightRounding.Id;
        if (node is LinkNode and not AuxiliaryLinkNode) return node.Id;
        return GraphEditor.AuxiliaryLinkOutputs(_root)
            .FirstOrDefault(output => string.Equals(output.ProducerId, node.Id, StringComparison.OrdinalIgnoreCase))?.Id
            ?? node.Id;
    }

    private IReadOnlyList<string> ConnectedLinkIds(Node node)
    {
        List<Node> availableNodes = GraphEditor.AllNodes(_root.Nodes).ToList();
        return GraphEditor.DataInputEdges(node)
            .Where(edge => GraphEditor.IsMultiLinkInput(node, edge.Input))
            .SelectMany(edge =>
            {
                Node? source = availableNodes.FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, edge.SourceId, StringComparison.OrdinalIgnoreCase));
                if (source == null || !GraphEditor.IsLinkOutput(source, edge.OutputPort))
                    return Enumerable.Empty<string>();
                if (source is LoopGeometryNode && edge.OutputPort == LoopGeometryNode.LinksOutputPin)
                    return _loopOutputLinkIds.TryGetValue(source.Id, out List<string>? outputIds)
                        ? outputIds
                        : Enumerable.Empty<string>();
                if (source is OffsetGeometryNode && edge.OutputPort == OffsetGeometryNode.LinksOutputPin)
                    return _offsetOutputLinkIds.TryGetValue(source.Id, out List<string>? offsetOutputIds)
                        ? offsetOutputIds
                        : Enumerable.Empty<string>();
                if (source is ShapeNode) return Enumerable.Empty<string>();
                return [GeneratedLinkId(source)];
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private string ConnectedLinkDisplayValue(Node node, string value) => string.Join(",",
        value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Concat(ConnectedLinkIds(node))
            .Distinct(StringComparer.OrdinalIgnoreCase));

    public event Action? ErrorChanged;
    private void OnError() => ErrorChanged?.Invoke();

}