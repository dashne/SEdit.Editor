using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Win32;
using SEdit.Core;
using SEdit.Editor.Nodes.nodeVms;
using CorePoint = SEdit.Core.Point;
using CoreLink = SEdit.Core.Link;
using Path = System.IO.Path;

namespace SEdit.Editor;

public partial class MainWindow : Window
{
    private Graph? _graph;
    private string? _path;
    private Result? _result;
    private double _scale = 60;
    private double _minorGridSpacing = 0.01;
    private double _majorGridSpacing = 0.1;
    private double _previewTextSize = 13;
    private bool _showGrid = true;
    private bool _showPointLabels = true;
    private bool _showLinkLabels = true;
    private bool _showShapeLabels = true;
    private bool _showPointCodes = true;
    private bool _showLinkCodes = true;
    private bool _showShapeCodes = true;
    private bool _layoutMode;
    private bool _loadingPreviewPreferences;
    private bool _restoringGraphViewport;
    private bool _graphViewportRestored;
    private double _graphViewportX;
    private double _graphViewportY;
    private double _graphViewportZoom = 1;
    private DependencyPropertyDescriptor? _graphViewportLocationDescriptor;
    private readonly DispatcherTimer _graphViewportSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private string? _dragging;
    private string? _targetGuideDraggingName;
    private TargetParameterType? _targetGuideDraggingType;
    private bool _targetGuideDragMoved;
    private double _targetGuideDragStartCursorValue;
    private double _targetGuideDragStartValue;
    private string? _surfaceDraggingTargetName;
    private Guid? _selectedSurfaceVertexId;
    private Guid? _surfaceDraggingVertexId;
    private bool _surfaceDragMoved;
    private bool _panning;
    private System.Windows.Point _panStart;
    private double _panStartX;
    private double _panStartY;
    private string? _pickingShape;
    private ShapePickMode? _shapePickMode;
    private readonly List<string> _pickedShapeLinks = new();
    private string? _highlightedGraphNodeId;
    private PreviewHitTag? _highlightedPreviewElement;
    private Dictionary<string, string> _previewNodeByElementId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Brush PreviewSelectionOutlineBrush = new SolidColorBrush(Color.FromRgb(175, 70, 255));
    private bool _nodePaletteExpanded;
    private string? _nodePaletteDragKind;
    private System.Windows.Point _nodePaletteDragStart;
    private ParamVm? _parameterDragSource;
    private System.Windows.Point _parameterDragStart;
    private TargetParameterVm? _targetDragSource;
    private System.Windows.Point _targetDragStart;
    private bool _dirty;
    private GraphVm? _vm;

    private enum ShapePickMode { Area, Links }
    private enum PreviewElementKind { Point, Link, Shape }
    private sealed record PreviewHitTag(PreviewElementKind Kind, string ElementId, string? NodeId);
    private sealed record SurfaceHandleTag(string TargetName, Guid VertexId);
    private const string NodePaletteDataFormat = "SEdit.NodeKind";
    private sealed record NodeMenuDefinition(string Kind, string Label, string IconKey, string ToolTip, string Category = "General");

    private static readonly NodeMenuDefinition[] NodeMenuDefinitions =
    [
        new("Point", "Point", "NodePointIcon", "Add a point geometry node.", "Geometry"),
        new("Link", "Link", "NodeLinkIcon", "Add a link geometry node.", "Geometry"),
        new("Shape", "Shape", "NodeShapeIcon", "Add a shape geometry node.", "Geometry"),
        new("AuxiliaryPoint", "Auxiliary Point", "NodePointIcon", "Add an auxiliary point for construction and calculations.", "Auxiliary"),
        new("AuxiliaryLink", "Auxiliary Link", "NodeLinkIcon", "Add an auxiliary link for construction and calculations.", "Auxiliary"),
        new("AuxiliaryCurve", "Auxiliary Curve", "NodeLinkIcon", "Add a tessellated auxiliary curve.", "Auxiliary"),
        new("AuxiliarySurfaceLink", "Auxiliary Surface Link", "NodeLinkIcon", "Add an auxiliary link along a target surface.", "Auxiliary"),
        new("AuxiliaryIntersection", "Auxiliary Intersection", "NodePointIcon", "Create an auxiliary point at geometry intersections.", "Auxiliary"),
        new("AuxiliaryMarkPoint", "Auxiliary Mark Point", "NodePointIcon", "Add an auxiliary mark point relative to another point.", "Auxiliary"),
        new("IntersectionPoint", "Intersection Point", "NodePointIcon", "Create a coded point at geometry intersections.", "Advanced Geometry"),
        new("GetMarkPoint", "Get Mark Point", "NodePointIcon", "Create a coded point relative to another point and assign it a mark.", "Advanced Geometry"),
        new("FilletArc", "Fillet Arc", "NodeLinkIcon", "Create a tangent arc between two links.", "Advanced Geometry"),
        new("OffsetGeometry", "Offset Geometry", "NodeLinkIcon", "Offset selected straight-link geometry.", "Advanced Geometry"),
        new("LoopGeometry", "Loop Geometry", "NodeLinkIcon", "Repeat selected links up to a count or surface target.", "Advanced Geometry"),
        new("SurfaceLink", "Surface Link", "NodeLinkIcon", "Create a coded link along a target surface.", "Advanced Geometry"),
        new("Curve", "Curve", "NodeLinkIcon", "Create a coded tessellated curve.", "Advanced Geometry"),
        new("DaylightRounding", "Daylight Rounding", "NodeLinkIcon", "Round a daylight link to a target surface.", "Advanced Geometry"),
        new("Set", "Set variable", "NodeSetIcon", "Add a variable assignment node."),
        new("Property", "Property", "NodePropertyIcon", "Add a geometry property node."),
        new("Baseline", "Baseline", "NodePropertyIcon", "Read a baseline property."),
        new("SE", "SE", "NodePropertyIcon", "Read superelevation values and availability."),
        new("Cant", "Cant", "NodePropertyIcon", "Read Cant properties."),
        new("Math", "Math", "NodeMathIcon", "Add a math operation node."),
        new("Logic", "Logic", "NodeLogicIcon", "Add a logic operation node."),
        new("Branch", "Branch", "NodeBranchIcon", "Add a conditional branch node."),
        new("LayoutMode", "Layout mode", "LayoutModeIcon", "Branch based on whether layout mode is active."),
        new("Loop", "Loop", "NodeLoopIcon", "Add a loop node."),
        new("Call", "Call function", "NodeCallIcon", "Add a function call node."),
        new("Output", "Set output", "NodeOutputIcon", "Add an output assignment node.")
    ];

    private sealed class PreviewPreferences
    {
        public double MinorGridSpacing { get; set; } = 0.01;
        public double MajorGridSpacing { get; set; } = 0.1;
        public double PreviewTextSize { get; set; } = 13;
        public bool ShowGrid { get; set; } = true;
        public bool ShowPointLabels { get; set; } = true;
        public bool ShowLinkLabels { get; set; } = true;
        public bool ShowShapeLabels { get; set; } = true;
        public bool ShowPointCodes { get; set; } = true;
        public bool ShowLinkCodes { get; set; } = true;
        public bool ShowShapeCodes { get; set; } = true;
        public bool IsLayoutMode { get; set; }
        public double Scale { get; set; } = 60;
        public double PanX { get; set; }
        public double PanY { get; set; }
        public double GraphViewportX { get; set; }
        public double GraphViewportY { get; set; }
        public double GraphViewportZoom { get; set; } = 1;
    }

    public MainWindow()
    {
        _loadingPreviewPreferences = true;
        InitializeComponent();
        _graphViewportLocationDescriptor = DependencyPropertyDescriptor.FromProperty(
            Nodify.NodifyEditor.ViewportLocationProperty, typeof(Nodify.NodifyEditor))
            ?? throw new InvalidOperationException("Nodify viewport location tracking is unavailable.");
        _graphViewportLocationDescriptor.AddValueChanged(GraphViewportEditor, OnGraphViewportLocationChanged);
        _graphViewportSaveTimer.Tick += OnGraphViewportSaveTimerTick;
        LoadPreviewPreferences();
        _loadingPreviewPreferences = false;
        string[] args = Environment.GetCommandLineArgs();
        string? last = ReadLast();
        if (args.Length > 1 && File.Exists(args[1])) Load(args[1]);
        else if (last != null) Load(last);
        else Status.Text = "Click New... or Open...";
    }

    private static string LastFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SEdit", "last.txt");

    private static string PreviewPreferencesFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SEdit", "preview-settings.json");

    private void LoadPreviewPreferences()
    {
        if (!File.Exists(PreviewPreferencesFile)) return;

        try
        {
            var preferences = JsonSerializer.Deserialize<PreviewPreferences>(File.ReadAllText(PreviewPreferencesFile));
            if (preferences == null ||
                !double.IsFinite(preferences.MinorGridSpacing) || preferences.MinorGridSpacing <= 0 ||
                !double.IsFinite(preferences.MajorGridSpacing) || preferences.MajorGridSpacing <= preferences.MinorGridSpacing ||
                !double.IsFinite(preferences.PreviewTextSize) || preferences.PreviewTextSize is < 8 or > 32 ||
                !double.IsFinite(preferences.Scale) || preferences.Scale is < 5 or > 2000 ||
                !double.IsFinite(preferences.PanX) || !double.IsFinite(preferences.PanY) ||
                !double.IsFinite(preferences.GraphViewportX) || !double.IsFinite(preferences.GraphViewportY) ||
                !double.IsFinite(preferences.GraphViewportZoom) || preferences.GraphViewportZoom <= 0)
                throw new JsonException("Preview settings contain invalid values.");

            _minorGridSpacing = preferences.MinorGridSpacing;
            _majorGridSpacing = preferences.MajorGridSpacing;
            _previewTextSize = preferences.PreviewTextSize;
            _scale = preferences.Scale;
            _panX = preferences.PanX;
            _panY = preferences.PanY;
            _graphViewportX = preferences.GraphViewportX;
            _graphViewportY = preferences.GraphViewportY;
            _graphViewportZoom = preferences.GraphViewportZoom;

            _loadingPreviewPreferences = true;
            _showGrid = GridToggle.IsChecked = preferences.ShowGrid;
            _showPointLabels = PointLabelsToggle.IsChecked = preferences.ShowPointLabels;
            _showLinkLabels = LinkLabelsToggle.IsChecked = preferences.ShowLinkLabels;
            _showShapeLabels = ShapeLabelsToggle.IsChecked = preferences.ShowShapeLabels;
            _showPointCodes = PointCodesToggle.IsChecked = preferences.ShowPointCodes;
            _showLinkCodes = LinkCodesToggle.IsChecked = preferences.ShowLinkCodes;
            _showShapeCodes = ShapeCodesToggle.IsChecked = preferences.ShowShapeCodes;
            _layoutMode = LayoutModeToggle.IsChecked = preferences.IsLayoutMode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            MessageBox.Show(this, $"Could not load preview settings: {ex.Message}", "Preview Settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _loadingPreviewPreferences = false;
        }
    }

    private void SavePreviewPreferences(bool showError = false)
    {
        var preferences = new PreviewPreferences
        {
            MinorGridSpacing = _minorGridSpacing,
            MajorGridSpacing = _majorGridSpacing,
            PreviewTextSize = _previewTextSize,
            ShowGrid = _showGrid,
            ShowPointLabels = _showPointLabels,
            ShowLinkLabels = _showLinkLabels,
            ShowShapeLabels = _showShapeLabels,
            ShowPointCodes = _showPointCodes,
            ShowLinkCodes = _showLinkCodes,
            ShowShapeCodes = _showShapeCodes,
            IsLayoutMode = _layoutMode,
            Scale = _scale,
            PanX = _panX,
            PanY = _panY,
            GraphViewportX = _graphViewportX,
            GraphViewportY = _graphViewportY,
            GraphViewportZoom = _graphViewportZoom
        };

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreviewPreferencesFile)!);
            File.WriteAllText(PreviewPreferencesFile, JsonSerializer.Serialize(preferences, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (showError)
                MessageBox.Show(this, $"Could not save preview settings: {ex.Message}", "Preview Settings",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                Status.Text = $"Could not save preview settings: {ex.Message}";
        }
    }

    private static string? ReadLast()
    {
        try { return File.Exists(LastFile) && File.ReadAllText(LastFile).Trim() is { Length: > 0 } p && File.Exists(p) ? p : null; }
        catch (IOException) { return null; }
    }

    private static void RememberLast(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LastFile)!);
            File.WriteAllText(LastFile, path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void OnNew(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Graph (*.json)|*.json", FileName = "new_subassembly", AddExtension = true, DefaultExt = ".json" };
        if (dialog.ShowDialog() != true) return;

        // Two points and a link, so there is something to drag and the .pkt is valid at once.
        var graph = new Graph
        {
            Entry = "P1",
            Nodes =
            {
                new PointNode { Id = "P1", Next = "P2", Pos = new NodePos(40, 40) },
                new PointNode { Id = "P2", From = "P1", Dx = "3", Dy = "0", LinkCode = "", Pos = new NodePos(270, 40) }
            }
        };
        try { File.WriteAllText(dialog.FileName, GraphJson.Save(graph)); }
        catch (Exception ex) { Status.Text = ex.Message; return; }

        Load(dialog.FileName);
        _dirty = true;
        Save(); // writes the .pkt too
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Graph (*.json)|*.json" };
        if (dialog.ShowDialog() == true) Load(dialog.FileName);
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        if (_graph == null || _path == null) { MessageBox.Show("Open or create a graph first."); return; }
        string pkt = Path.ChangeExtension(_path, ".pkt");
        string name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(pkt), "[^A-Za-z0-9_]", "_");
        if (char.IsAsciiDigit(name[0])) name = "_" + name;
        var issues = PktWriter.Check(_graph, name);
        if (issues.Count > 0)
        {
            MessageBox.Show("Cannot write the .pkt yet:\n\n- " + string.Join("\n- ", issues), "Export .pkt");
            return;
        }
        Status.Text = WritePkt();
        MessageBox.Show(pkt, "Export .pkt");
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) Load(files[0]);
    }

    private void Load(string path)
    {
        try
        {
            _graph = GraphJson.Load(File.ReadAllText(path));
            _path = path;
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
            return;
        }

        _vm = new GraphVm(_graph, (graph, save) =>
        {
            _graph = graph;
            _dirty = true;
            if (save) Save();
            Redraw();
        });
        _vm.IsLayoutMode = _layoutMode;
        _vm.PropertyChanged += OnGraphVmPropertyChanged;
        _vm.ShapeAreaPickRequested += BeginShapeAreaPick;
        _vm.ShapeLinksPickRequested += BeginShapeLinksPick;
        _vm.ShapeLinksFinishRequested += FinishShapeLinksPick;
        _vm.ShapePickCancelRequested += CancelShapePick;
        _vm.ShapeListPickRequested += nodeId => ShowLinkList(nodeId, "Links");
        _vm.LinkListPickRequested += ShowLinkList;
        _vm.ErrorChanged += () => ErrorText.Text = _vm.Error.Length > 0 ? _vm.Error : _vm.Summary;
        Workspace.DataContext = _vm;
        ErrorText.Text = _vm.Summary;

        RememberLast(path);
        Redraw();
    }

    private Vector Origin => new(60 + _panX, View.ActualHeight / 2 + _panY);
    private double _panX;
    private double _panY;
    private bool IsPreviewMirrored => _graph?.Parameters.FirstOrDefault(parameter => parameter.Name == "Side")?.Default == (int)SASide.Left;

    private System.Windows.Point ToScreen(double x, double y, bool isOffsetTargeted = false) =>
        new(Origin.X + (IsPreviewMirrored && !isOffsetTargeted ? -x : x) * _scale, Origin.Y - y * _scale);

    private (double X, double Y) ToModel(System.Windows.Point p, bool isOffsetTargeted = false) =>
        (IsPreviewMirrored && !isOffsetTargeted ? -(p.X - Origin.X) / _scale : (p.X - Origin.X) / _scale,
            (Origin.Y - p.Y) / _scale);

    private System.Windows.Point ToScreen(CorePoint point) => ToScreen(point.X, point.Y, point.IsOffsetTargeted);

    private void Redraw()
    {
        if (_graph == null) return;
        string? runError = null;
        _vm?.SetExecutionIssues(Array.Empty<ExecutionIssue>());
        _vm?.SetExecutionTrace(Array.Empty<TraceStep>());
        try
        {
            _result = Executor.Run(_graph, _vm?.PreviewValues, _vm?.PreviewTargetValues, _layoutMode);
            _vm?.SetExecutionIssues(_result.ExecutionIssues);
            _vm?.SetExecutionTrace(_result.Trace, _result.LoopOutputLinkIds, _result.OffsetOutputLinkIds);
        }
        catch (GraphException ex)
        {
            if (ex.PartialResult is { } partialResult)
                _vm?.SetExecutionTrace(partialResult.Trace, partialResult.LoopOutputLinkIds, partialResult.OffsetOutputLinkIds);
            runError = ex.Message; // keep the last good result, but still draw so zoom and pan keep working
        }

        View.Children.Clear();
        DrawGrid();
        Vector origin = Origin;
        View.Children.Add(Line(new System.Windows.Point(0, origin.Y), new System.Windows.Point(View.ActualWidth, origin.Y), Brushes.Red, 1.5));
        View.Children.Add(Line(new System.Windows.Point(origin.X, 0), new System.Windows.Point(origin.X, View.ActualHeight), Brushes.Lime, 1.5));
        DrawTargetGuides(origin);
        if (_result == null)
        {
            DrawSurfaceProfiles();
            Status.Text = _vm?.IsSurfaceEditMode == true
                ? "Surface edit: click to add, drag a point to move, select and press Delete to remove, Esc to finish."
                : runError ?? "Preview is not available";
            return;
        }

        var points = ResultPointsByName();
        var linkReferences = ResultLinkReferences();
        _previewNodeByElementId = BuildPreviewNodeMap(linkReferences);
        foreach (var reference in linkReferences)
            if (reference.Link.PathPoints is { Count: > 0 })
                foreach (CorePoint pathPoint in reference.Link.PathPoints)
                    points.TryAdd(pathPoint.Name, pathPoint);
        var internalShapeNames = _result.Shapes.SelectMany(shape => shape.InternalShapes)
            .Select(shape => shape.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var shape in _result.Shapes)
        {
            if (internalShapeNames.Contains(shape.Name)) continue;
            var shapeLinks = new List<(string Id, CoreLink Link)>();
            var includedShapes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void IncludeShapeBoundaries(SEdit.Core.Shape current)
            {
                if (!includedShapes.Add(current.Name)) return;
                shapeLinks.AddRange(linkReferences
                    .Where(reference => current.Links.Contains(reference.Link))
                    .Select(reference => (reference.Id, reference.Link)));
                foreach (SEdit.Core.Shape internalShape in current.InternalShapes)
                    IncludeShapeBoundaries(internalShape);
            }
            IncludeShapeBoundaries(shape);
            shapeLinks = shapeLinks.DistinctBy(reference => reference.Id, StringComparer.OrdinalIgnoreCase).ToList();
            var contours = ShapeAreaPicker.FindClosedBoundaries(shapeLinks, points)
                .Select(boundary => (Boundary: boundary, Points: boundary.Points.Select(ToScreen).ToList()))
                .Where(contour => contour.Points.Count >= 3)
                .ToList();
            if (contours.Count == 0) continue;

            var geometry = new System.Windows.Media.StreamGeometry
            {
                FillRule = System.Windows.Media.FillRule.EvenOdd
            };
            using (var context = geometry.Open())
                foreach (var contour in contours)
                {
                    context.BeginFigure(contour.Points[0], isFilled: true, isClosed: true);
                    context.PolyLineTo(new PointCollection(contour.Points.Skip(1)), isStroked: true, isSmoothJoin: false);
                }
            geometry.Freeze();
            var primaryContour = contours.OrderByDescending(contour => contour.Boundary.Area).First().Points;
            PreviewHitTag shapeHit = CreatePreviewHitTag(PreviewElementKind.Shape, shape.Name);
            bool shapeHighlighted = IsPreviewElementHighlighted(shapeHit);
            View.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geometry,
                Fill = new SolidColorBrush(Color.FromArgb(shapeHighlighted ? (byte)75 : (byte)45,
                    shapeHighlighted ? (byte)50 : (byte)255,
                    shapeHighlighted ? (byte)205 : (byte)180,
                    shapeHighlighted ? (byte)50 : (byte)0)),
                Stroke = shapeHighlighted ? PreviewSelectionOutlineBrush : Brushes.Gold,
                StrokeThickness = shapeHighlighted ? 3.5 : 1,
                IsHitTestVisible = true,
                Tag = shapeHit,
                ToolTip = $"Shape {shape.Name}: {shape.Code}"
            });

            var center = new System.Windows.Point(primaryContour.Average(point => point.X), primaryContour.Average(point => point.Y));
            DrawElementAnnotations(shape.Name, shape.Code, center, ReadableAngle(primaryContour[0], primaryContour[1]),
                _showShapeLabels, _showShapeCodes, Brushes.LightGray, Brushes.LightGoldenrodYellow, shapeHit);
        }

        foreach (var reference in linkReferences)
        {
            var link = reference.Link;
            PreviewHitTag linkHit = CreatePreviewHitTag(PreviewElementKind.Link, reference.Id);
            bool linkHighlighted = IsPreviewElementHighlighted(linkHit);
            Brush brush = linkHighlighted || _pickedShapeLinks.Contains(reference.Id, StringComparer.OrdinalIgnoreCase)
                ? linkHighlighted ? Brushes.LimeGreen : Brushes.Gold
                : Brushes.DeepSkyBlue;
            var pathPoints = new List<CorePoint> { points[link.Start] };
            if (link.PathPoints is { Count: > 0 }) pathPoints.AddRange(link.PathPoints);
            pathPoints.Add(points[link.End]);
            if (linkHighlighted) DrawLinkSelectionOutline(pathPoints, link.IsCurve);
            if (link.IsCurve)
            {
                var curve = SmoothCurve(pathPoints, brush, linkHighlighted ? 4 : 2);
                curve.IsHitTestVisible = true;
                curve.Tag = linkHit;
                View.Children.Add(curve);
            }
            else
                for (int i = 0; i < pathPoints.Count - 1; i++)
                {
                    var segment = Line(ToScreen(pathPoints[i]), ToScreen(pathPoints[i + 1]), brush, linkHighlighted ? 4 : 2);
                    segment.IsHitTestVisible = true;
                    segment.Tag = linkHit;
                    View.Children.Add(segment);
                }
            var start = ToScreen(pathPoints[0]);
            var end = ToScreen(pathPoints[^1]);
            var middle = new System.Windows.Point((start.X + end.X) / 2, (start.Y + end.Y) / 2);
            DrawElementAnnotations(reference.Id, link.Code, middle, ReadableAngle(start, end),
                _showLinkLabels, _showLinkCodes, Brushes.LightSkyBlue, Brushes.LightGoldenrodYellow, linkHit);
        }

        for (int index = 0; index < _result.AuxiliaryLinks.Count; index++)
        {
            var link = _result.AuxiliaryLinks[index];
            string linkId = _result.AuxiliaryLinkIds[index];
            PreviewHitTag auxiliaryLinkHit = CreatePreviewHitTag(PreviewElementKind.Link, linkId);
            bool auxiliaryLinkHighlighted = IsPreviewElementHighlighted(auxiliaryLinkHit);
            var pathPoints = new List<CorePoint> { points[link.Start] };
            if (link.PathPoints is { Count: > 0 }) pathPoints.AddRange(link.PathPoints);
            pathPoints.Add(points[link.End]);
            if (auxiliaryLinkHighlighted) DrawLinkSelectionOutline(pathPoints, link.IsCurve);
            if (link.IsCurve)
            {
                var curve = SmoothCurve(pathPoints, auxiliaryLinkHighlighted ? Brushes.LimeGreen : Brushes.HotPink,
                    auxiliaryLinkHighlighted ? 4 : 2.5);
                curve.StrokeDashArray = new DoubleCollection { 4, 3 };
                curve.IsHitTestVisible = true;
                curve.Tag = auxiliaryLinkHit;
                curve.ToolTip = $"Auxiliary Curve {linkId}: {link.Start} -> {link.End}";
                View.Children.Add(curve);
            }
            else
            {
                for (int i = 0; i < pathPoints.Count - 1; i++)
                {
                    var line = Line(ToScreen(pathPoints[i]), ToScreen(pathPoints[i + 1]),
                        auxiliaryLinkHighlighted ? Brushes.LimeGreen : Brushes.HotPink, auxiliaryLinkHighlighted ? 4 : 2.5);
                    line.StrokeDashArray = new DoubleCollection { 4, 3 };
                    line.IsHitTestVisible = true;
                    line.Tag = auxiliaryLinkHit;
                    line.ToolTip = $"Auxiliary Link {linkId}: {link.Start} -> {link.End}";
                    View.Children.Add(line);
                }
            }
            var start = ToScreen(pathPoints[0]);
            var end = ToScreen(pathPoints[^1]);
            DrawElementAnnotations(linkId, link.Code, new System.Windows.Point((start.X + end.X) / 2, (start.Y + end.Y) / 2),
                ReadableAngle(start, end), _showLinkLabels, _showLinkCodes, Brushes.LightSkyBlue, Brushes.LightGoldenrodYellow,
                auxiliaryLinkHit);
        }

        foreach (var p in _result.AuxiliaryPoints)
        {
            var at = ToScreen(p);
            PreviewHitTag auxiliaryPointHit = CreatePreviewHitTag(PreviewElementKind.Point, p.Name);
            bool auxiliaryPointHighlighted = IsPreviewElementHighlighted(auxiliaryPointHit);
            if (auxiliaryPointHighlighted) DrawPointSelectionOutline(at);
            if (!p.IsValid)
            {
                var invalid = new Ellipse
                {
                    Width = 14,
                    Height = 14,
                    Fill = Brushes.Transparent,
                    Stroke = Brushes.Red,
                    StrokeThickness = 2,
                    Tag = auxiliaryPointHit,
                    ToolTip = $"Invalid Auxiliary Point {p.Name}: {p.Error}"
                };
                Canvas.SetLeft(invalid, at.X - 7);
                Canvas.SetTop(invalid, at.Y - 7);
                View.Children.Add(invalid);
                View.Children.Add(Line(new System.Windows.Point(at.X - 5, at.Y - 5), new System.Windows.Point(at.X + 5, at.Y + 5), Brushes.Red, 2));
                View.Children.Add(Line(new System.Windows.Point(at.X - 5, at.Y + 5), new System.Windows.Point(at.X + 5, at.Y - 5), Brushes.Red, 2));
                continue;
            }
            var dot = new Ellipse
            {
                Width = auxiliaryPointHighlighted ? 18 : 12,
                Height = auxiliaryPointHighlighted ? 18 : 12,
                Fill = auxiliaryPointHighlighted ? Brushes.LimeGreen : Brushes.MediumPurple,
                Stroke = auxiliaryPointHighlighted ? Brushes.Black : Brushes.White,
                StrokeThickness = 2,
                Tag = auxiliaryPointHit,
                ToolTip = p.MarkName is { Length: > 0 } markName
                    ? $"Auxiliary Mark Point {markName} ({p.Name})"
                    : $"Auxiliary Point {p.Name}"
            };
            Canvas.SetLeft(dot, at.X - dot.Width / 2);
            Canvas.SetTop(dot, at.Y - dot.Height / 2);
            View.Children.Add(dot);
        }

        foreach (var p in _result.Points)
        {
            var at = ToScreen(p);
            PreviewHitTag pointHit = CreatePreviewHitTag(PreviewElementKind.Point, p.Name);
            bool pointHighlighted = IsPreviewElementHighlighted(pointHit);
            if (pointHighlighted) DrawPointSelectionOutline(at);
            if (!p.IsValid)
            {
                var invalid = new Ellipse
                {
                    Width = 14,
                    Height = 14,
                    Fill = Brushes.Transparent,
                    Stroke = Brushes.Red,
                    StrokeThickness = 2,
                    Tag = pointHit,
                    ToolTip = $"Invalid Point {p.Name}: {p.Error}"
                };
                Canvas.SetLeft(invalid, at.X - 7);
                Canvas.SetTop(invalid, at.Y - 7);
                View.Children.Add(invalid);
                View.Children.Add(Line(new System.Windows.Point(at.X - 5, at.Y - 5), new System.Windows.Point(at.X + 5, at.Y + 5), Brushes.Red, 2));
                View.Children.Add(Line(new System.Windows.Point(at.X - 5, at.Y + 5), new System.Windows.Point(at.X + 5, at.Y - 5), Brushes.Red, 2));
                continue;
            }
            var dot = new Ellipse
            {
                Width = pointHighlighted ? 18 : 12,
                Height = pointHighlighted ? 18 : 12,
                Fill = pointHighlighted ? Brushes.LimeGreen : Brushes.Orange,
                Stroke = pointHighlighted ? Brushes.Black : null,
                StrokeThickness = pointHighlighted ? 2 : 0,
                Tag = pointHit,
                Cursor = Cursors.Hand
            };
            Canvas.SetLeft(dot, at.X - dot.Width / 2);
            Canvas.SetTop(dot, at.Y - dot.Height / 2);
            View.Children.Add(dot);

            DrawElementAnnotations(p.Name, p.Code, at, FindPointAngle(p.Name, linkReferences, points),
                _showPointLabels, _showPointCodes, Brushes.LightGray, Brushes.LightGoldenrodYellow, pointHit);
        }
        DrawSurfaceProfiles();
        string? executionIssue = _result.ExecutionIssues.Count == 0 ? null
            : $"Preview issue at {_result.ExecutionIssues[0].NodeId}: {_result.ExecutionIssues[0].Message}" +
              (_result.ExecutionIssues.Count > 1 ? $" (+{_result.ExecutionIssues.Count - 1} more)" : "");
        Status.Text = _vm?.IsSurfaceEditMode == true
            ? "Surface edit: click to add, drag a point to move, select and press Delete to remove, Esc to finish."
            : runError != null ? "Preview not updated: " + runError : executionIssue ?? (_dirty ? "Unsaved" : _path ?? "");
    }

    private static Line Line(System.Windows.Point a, System.Windows.Point b, Brush brush, double width) =>
        new() { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = brush, StrokeThickness = width, IsHitTestVisible = false };

    private System.Windows.Shapes.Path SmoothCurve(IReadOnlyList<CorePoint> points, Brush brush, double width)
    {
        if (points.Count < 2) return new System.Windows.Shapes.Path();
        var screenPoints = points.Select(ToScreen).ToList();
        var figure = new PathFigure { StartPoint = screenPoints[0], IsClosed = false, IsFilled = false };
        var segments = new PathSegmentCollection();
        for (int i = 0; i < screenPoints.Count - 1; i++)
        {
            var p0 = i == 0 ? screenPoints[i] : screenPoints[i - 1];
            var p1 = screenPoints[i];
            var p2 = screenPoints[i + 1];
            var p3 = i + 2 < screenPoints.Count ? screenPoints[i + 2] : p2;
            var c1 = new System.Windows.Point(p1.X + (p2.X - p0.X) / 6.0, p1.Y + (p2.Y - p0.Y) / 6.0);
            var c2 = new System.Windows.Point(p2.X - (p3.X - p1.X) / 6.0, p2.Y - (p3.Y - p1.Y) / 6.0);
            segments.Add(new BezierSegment(c1, c2, p2, true));
        }
        figure.Segments = segments;
        return new System.Windows.Shapes.Path
        {
            Data = new PathGeometry([figure]),
            Stroke = brush,
            StrokeThickness = width,
            IsHitTestVisible = false
        };
    }

    private void DrawTargetGuides(Vector origin)
    {
        if (_vm == null) return;
        foreach (var (name, type, value) in _vm.TargetGuides)
        {
            bool isOffset = type == TargetParameterType.Offset;
            double coordinate = isOffset ? ToScreen(value, 0, isOffsetTargeted: true).X : ToScreen(0, value).Y;
            var guide = isOffset
                ? Line(new System.Windows.Point(coordinate, 0), new System.Windows.Point(coordinate, View.ActualHeight), Brushes.Gold, 1.5)
                : Line(new System.Windows.Point(0, coordinate), new System.Windows.Point(View.ActualWidth, coordinate), Brushes.Gold, 1.5);
            guide.StrokeDashArray = new DoubleCollection { 5, 3 };
            guide.ToolTip = $"{name}: {type} {value:0.###}";
            View.Children.Add(guide);

            var label = new TextBlock
            {
                Text = $"{name} ({value:0.###})",
                Foreground = Brushes.Gold,
                FontSize = _previewTextSize,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(label, isOffset ? coordinate + 5 : origin.X + 5);
            Canvas.SetTop(label, isOffset ? Math.Max(2, origin.Y - _previewTextSize - 4) : Math.Max(2, coordinate - _previewTextSize - 4));
            View.Children.Add(label);
        }
    }

    private void DrawSurfaceProfiles()
    {
        if (_vm == null) return;
        Brush surfaceBrush = new SolidColorBrush(Color.FromRgb(72, 196, 173));
        foreach (var (name, value, isEnabled, vertices) in _vm.SurfaceProfiles)
        {
            bool isEditing = _vm.IsSurfaceEditMode &&
                string.Equals(name, _vm.EditingSurfaceName, StringComparison.OrdinalIgnoreCase);
            if (!isEnabled && !isEditing) continue;

            if (vertices.Count >= 2)
            {
                var profile = new Polyline
                {
                    Points = new PointCollection(GetSurfaceProfileScreenPoints(vertices)),
                    Stroke = surfaceBrush,
                    StrokeThickness = 3,
                    StrokeDashArray = new DoubleCollection { 5, 3 },
                    IsHitTestVisible = false,
                    ToolTip = $"{name} surface profile"
                };
                View.Children.Add(profile);
            }
            else
            {
                double y = ToScreen(0, value).Y;
                var guide = Line(new System.Windows.Point(0, y), new System.Windows.Point(View.ActualWidth, y), surfaceBrush, 3);
                guide.StrokeDashArray = new DoubleCollection { 5, 3 };
                guide.ToolTip = vertices.Count == 0
                    ? $"{name}: surface profile not defined; edit the profile to add points"
                    : $"{name}: add another point to define the surface profile";
                View.Children.Add(guide);
            }

            double labelY = vertices.Count > 0 ? ToScreen(vertices[0].X, vertices[0].Y).Y : ToScreen(0, value).Y;
            var label = new TextBlock
            {
                Text = name,
                Foreground = surfaceBrush,
                FontSize = _previewTextSize,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(label, 6);
            Canvas.SetTop(label, Math.Max(2, labelY - _previewTextSize - 4));
            View.Children.Add(label);

            if (!isEditing) continue;
            foreach (SurfaceVertex vertex in vertices)
            {
                var at = ToScreen(vertex.X, vertex.Y);
                bool selected = _selectedSurfaceVertexId == vertex.Id;
                var handle = new Ellipse
                {
                    Width = selected ? 13 : 10,
                    Height = selected ? 13 : 10,
                    Fill = selected ? Brushes.White : surfaceBrush,
                    Stroke = Brushes.White,
                    StrokeThickness = 1.5,
                    Cursor = Cursors.SizeAll,
                    Tag = new SurfaceHandleTag(name, vertex.Id),
                    ToolTip = $"Surface point ({vertex.X:0.###}, {vertex.Y:0.###})"
                };
                Canvas.SetLeft(handle, at.X - handle.Width / 2);
                Canvas.SetTop(handle, at.Y - handle.Height / 2);
                View.Children.Add(handle);
            }
        }
    }

    private List<System.Windows.Point> GetSurfaceProfileScreenPoints(IReadOnlyList<SurfaceVertex> vertices)
    {
        var points = vertices.Select(vertex => ToScreen(vertex.X, vertex.Y)).ToList();
        if (vertices.Count < 2) return points;

        double modelAtScreenLeft = ToModel(new System.Windows.Point(0, 0)).X;
        double modelAtScreenRight = ToModel(new System.Windows.Point(View.ActualWidth, 0)).X;
        double firstModelX = Math.Min(modelAtScreenLeft, modelAtScreenRight);
        double lastModelX = Math.Max(modelAtScreenLeft, modelAtScreenRight);
        if (firstModelX < vertices[0].X && TryGetSurfaceEndSlope(vertices, fromStart: true, out double leftSlope))
            points.Insert(0, ToScreen(firstModelX, vertices[0].Y + (firstModelX - vertices[0].X) * leftSlope));
        if (lastModelX > vertices[^1].X && TryGetSurfaceEndSlope(vertices, fromStart: false, out double rightSlope))
            points.Add(ToScreen(lastModelX, vertices[^1].Y + (lastModelX - vertices[^1].X) * rightSlope));
        if (IsPreviewMirrored) points.Reverse();
        return points;
    }

    private static bool TryGetSurfaceEndSlope(IReadOnlyList<SurfaceVertex> vertices, bool fromStart, out double slope)
    {
        int start = fromStart ? 0 : vertices.Count - 1;
        int step = fromStart ? 1 : -1;
        SurfaceVertex first = vertices[start];
        for (int i = start + step; i >= 0 && i < vertices.Count; i += step)
        {
            SurfaceVertex next = vertices[i];
            double dx = next.X - first.X;
            if (Math.Abs(dx) <= 1e-12) continue;
            slope = (next.Y - first.Y) / dx;
            return double.IsFinite(slope);
        }

        slope = 0;
        return false;
    }

    private bool TryFindTargetGuide(System.Windows.Point screenPoint, out TargetParameterVm? target)
    {
        target = null;
        if (_vm == null) return false;
        double closest = 8;

        foreach (TargetParameterVm candidate in _vm.TargetParameters.Where(parameter => parameter.IsEnabled))
        {
            double distance;
            if (candidate.Type == TargetParameterType.Offset)
            {
                distance = Math.Abs(screenPoint.X - ToScreen(candidate.Value, 0, isOffsetTargeted: true).X);
            }
            else if (candidate.Type == TargetParameterType.Elevation)
            {
                distance = Math.Abs(screenPoint.Y - ToScreen(0, candidate.Value).Y);
            }
            else
            {
                IReadOnlyList<SurfaceVertex>? profileVertices = _vm.SurfaceProfiles
                    .Where(item => string.Equals(item.Name, candidate.Name, StringComparison.OrdinalIgnoreCase))
                    .Select(item => item.Vertices)
                    .FirstOrDefault();
                if (profileVertices is { Count: >= 2 })
                {
                    List<System.Windows.Point> points = GetSurfaceProfileScreenPoints(profileVertices);
                    distance = Enumerable.Range(0, points.Count - 1)
                        .Select(index => DistanceToSegment(screenPoint, points[index], points[index + 1]))
                        .DefaultIfEmpty(double.PositiveInfinity).Min();
                }
                else
                {
                    distance = Math.Abs(screenPoint.Y - ToScreen(0, candidate.Value).Y);
                }
            }

            if (distance >= closest) continue;
            closest = distance;
            target = candidate;
        }

        return target != null;
    }

    private bool TryFindSurfaceVertex(System.Windows.Point screenPoint, out Guid vertexId)
    {
        vertexId = Guid.Empty;
        if (_vm?.EditingSurfaceName is not { } targetName) return false;
        double closest = 12;
        foreach (var profile in _vm.SurfaceProfiles.Where(profile =>
                     string.Equals(profile.Name, targetName, StringComparison.OrdinalIgnoreCase)))
            foreach (SurfaceVertex vertex in profile.Vertices)
            {
                double distance = (screenPoint - ToScreen(vertex.X, vertex.Y)).Length;
                if (distance >= closest) continue;
                closest = distance;
                vertexId = vertex.Id;
            }
        return vertexId != Guid.Empty;
    }

    private void DrawElementAnnotations(string labelText, string? codeText, System.Windows.Point center, double angle,
        bool showLabel, bool showCode, Brush labelBrush, Brush codeBrush, PreviewHitTag hitTag)
    {
        double radians = angle * Math.PI / 180;
        Vector top = new(Math.Sin(radians), -Math.Cos(radians));
        double offset = _previewTextSize + 2;

        if (showLabel)
            AddPreviewText(labelText, center + top * offset, labelBrush, angle, hitTag);
        if (showCode && !string.IsNullOrWhiteSpace(codeText))
            AddPreviewText(codeText, center - top * offset, codeBrush, angle, hitTag);
    }

    private void DrawPointSelectionOutline(System.Windows.Point center)
    {
        const double size = 27;
        var outline = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = Brushes.Transparent,
            Stroke = PreviewSelectionOutlineBrush,
            StrokeThickness = 3,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(outline, center.X - size / 2);
        Canvas.SetTop(outline, center.Y - size / 2);
        View.Children.Add(outline);
    }

    private void DrawLinkSelectionOutline(IReadOnlyList<CorePoint> pathPoints, bool isCurve)
    {
        if (pathPoints.Count < 2) return;
        if (isCurve)
        {
            var outline = SmoothCurve(pathPoints, PreviewSelectionOutlineBrush, 7);
            outline.IsHitTestVisible = false;
            View.Children.Add(outline);
            return;
        }

        for (int i = 0; i < pathPoints.Count - 1; i++)
            View.Children.Add(Line(ToScreen(pathPoints[i]), ToScreen(pathPoints[i + 1]), PreviewSelectionOutlineBrush, 7));
    }

    private void AddPreviewText(string text, System.Windows.Point center, Brush foreground, double angle, PreviewHitTag hitTag)
    {
        bool highlighted = IsPreviewElementHighlighted(hitTag);
        var label = new TextBlock
        {
            Text = text,
            Foreground = highlighted ? Brushes.LimeGreen : foreground,
            FontSize = highlighted ? _previewTextSize + 0.5 : _previewTextSize,
            FontWeight = highlighted ? FontWeights.Bold : FontWeights.Normal,
            Width = 180,
            Height = _previewTextSize + 4,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            RenderTransform = new RotateTransform(angle),
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            IsHitTestVisible = true,
            Tag = hitTag,
            Cursor = Cursors.Hand
        };
        Canvas.SetLeft(label, center.X - label.Width / 2);
        Canvas.SetTop(label, center.Y - label.Height / 2);
        View.Children.Add(label);
    }

    private Dictionary<string, string> BuildPreviewNodeMap(IReadOnlyList<(string Id, CoreLink Link)> linkReferences)
    {
        var nodeByElement = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (_graph == null) return nodeByElement;

        void Add(string? elementId, string nodeId)
        {
            if (!string.IsNullOrWhiteSpace(elementId)) nodeByElement.TryAdd(elementId, nodeId);
        }

        foreach (Node node in GraphEditor.AllNodes(_graph.Nodes))
        {
            switch (node)
            {
                case ShapeNode shape:
                    Add(shape.Id, shape.Id);
                    break;
                case PointNode point:
                    Add(point.Id, point.Id);
                    if (point.LinkCode != null) Add(point.LinkId ?? point.Id, point.Id);
                    break;
                case OffsetGeometryNode offset:
                    Add(offset.Id, offset.Id);
                    Add(offset.StartPointName, offset.Id);
                    Add(offset.EndPointName, offset.Id);
                    foreach (string outputId in GraphEditor.OffsetOutputLinkIds(_graph, offset)) Add(outputId, offset.Id);
                    break;
                case LoopGeometryNode loop:
                    Add(loop.Id, loop.Id);
                    Add(loop.LinkId ?? loop.Id, loop.Id);
                    Add(loop.StartPointName, loop.Id);
                    Add(loop.EndPointName, loop.Id);
                    if (_result != null && _result.LoopOutputLinkIds.TryGetValue(loop.Id, out List<string>? loopOutputs))
                        foreach (string outputId in loopOutputs) Add(outputId, loop.Id);
                    break;
                case SurfaceLinkNode surfaceLink:
                    Add(surfaceLink.LinkId ?? surfaceLink.Id, surfaceLink.Id);
                    Add(surfaceLink.StartPointName, surfaceLink.Id);
                    Add(surfaceLink.EndPointName, surfaceLink.Id);
                    break;
                case CurveNode curve:
                    Add(curve.LinkId ?? curve.Id, curve.Id);
                    Add(curve.StartPoint, curve.Id);
                    Add(curve.EndPoint, curve.Id);
                    break;
                case DaylightRoundingNode daylight:
                    Add(daylight.LinkId ?? daylight.Id, daylight.Id);
                    Add(daylight.StartPointName, daylight.Id);
                    Add(daylight.EndPointName, daylight.Id);
                    break;
                case FilletArcNode fillet:
                    Add(fillet.LinkId ?? fillet.Id, fillet.Id);
                    Add(fillet.StartPointName, fillet.Id);
                    Add(fillet.EndPointName, fillet.Id);
                    break;
                case LinkNode link when link is not AuxiliaryLinkNode:
                    Add(link.Id, link.Id);
                    break;
                case AuxiliaryLinkNode auxiliaryLink:
                    Add(auxiliaryLink.Id, auxiliaryLink.Id);
                    break;
            }
        }

        foreach (GraphEditor.AuxiliaryLinkOutput output in GraphEditor.AuxiliaryLinkOutputs(_graph))
            Add(output.Id, output.ProducerId);

        foreach (var reference in linkReferences)
        {
            if (!nodeByElement.TryGetValue(reference.Id, out string? nodeId)) continue;
            Add(reference.Link.Start, nodeId);
            Add(reference.Link.End, nodeId);
            if (reference.Link.PathPoints is { Count: > 0 })
                foreach (CorePoint point in reference.Link.PathPoints) Add(point.Name, nodeId);
        }

        if (_result != null)
            for (int index = 0; index < _result.AuxiliaryLinks.Count; index++)
            {
                if (!nodeByElement.TryGetValue(_result.AuxiliaryLinkIds[index], out string? nodeId)) continue;
                CoreLink link = _result.AuxiliaryLinks[index];
                Add(link.Start, nodeId);
                Add(link.End, nodeId);
                if (link.PathPoints is { Count: > 0 })
                    foreach (CorePoint point in link.PathPoints) Add(point.Name, nodeId);
            }
        return nodeByElement;
    }

    private PreviewHitTag CreatePreviewHitTag(PreviewElementKind kind, string elementId) =>
        new(kind, elementId, _previewNodeByElementId.GetValueOrDefault(elementId));

    private bool IsPreviewElementHighlighted(PreviewHitTag hitTag) =>
        hitTag == _highlightedPreviewElement ||
        hitTag.NodeId != null && string.Equals(hitTag.NodeId, _highlightedGraphNodeId, StringComparison.OrdinalIgnoreCase);

    private bool TryFindPreviewHit(object? source, System.Windows.Point screenPoint, out PreviewHitTag hitTag)
    {
        for (DependencyObject? current = source as DependencyObject; current != null && current != View;
             current = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (current is FrameworkElement { Tag: PreviewHitTag taggedElement })
            {
                hitTag = taggedElement;
                return true;
            }

        if (TryFindNearestLink(screenPoint, out string linkId))
        {
            hitTag = CreatePreviewHitTag(PreviewElementKind.Link, linkId);
            return true;
        }

        hitTag = null!;
        return false;
    }

    private void SelectAndFocusPreviewElement(PreviewHitTag hitTag)
    {
        _highlightedPreviewElement = hitTag;
        NodeVm? node = hitTag.NodeId == null ? null : FindVisiblePreviewNode(hitTag.NodeId);
        if (node != null && _vm != null)
        {
            _vm.SelectedNodes.Clear();
            _vm.Selected = node;
            _vm.SelectedNodes.Add(node);
        }
        Redraw();
        if (node == null) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            FrameworkElement? container = GraphViewportEditor.ItemContainerGenerator.ContainerFromItem(node) as FrameworkElement;
            double width = container is { ActualWidth: > 0 } ? container.ActualWidth : 280;
            double height = container is { ActualHeight: > 0 } ? container.ActualHeight : 180;
            GraphViewportEditor.FitToScreen(new Rect(node.Location.X - 30, node.Location.Y - 30, width + 60, height + 60));
            GraphViewportEditor.Focus();
        }));
    }

    private NodeVm? FindVisiblePreviewNode(string nodeId)
    {
        if (_vm == null) return null;
        NodeVm? visibleNode = _vm.Nodes.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, nodeId, StringComparison.OrdinalIgnoreCase));
        if (visibleNode != null || _graph == null) return visibleNode;

        GroupNode? containingGroup = _graph.Nodes.OfType<GroupNode>().FirstOrDefault(group =>
            GraphEditor.AllNodes(group.Nodes).Any(candidate =>
                string.Equals(candidate.Id, nodeId, StringComparison.OrdinalIgnoreCase)));
        return containingGroup == null
            ? null
            : _vm.Nodes.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, containingGroup.Id, StringComparison.OrdinalIgnoreCase));
    }

    private double FindPointAngle(string pointName, IReadOnlyList<(string Id, CoreLink Link)> links,
        IReadOnlyDictionary<string, CorePoint> points)
    {
        foreach (var reference in links)
        {
            if (!string.Equals(reference.Link.Start, pointName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(reference.Link.End, pointName, StringComparison.OrdinalIgnoreCase)) continue;
            if (!points.TryGetValue(reference.Link.Start, out var start) ||
                !points.TryGetValue(reference.Link.End, out var end)) continue;
            var screenStart = ToScreen(start);
            var screenEnd = ToScreen(end);
            if ((screenEnd - screenStart).Length > 1e-6) return ReadableAngle(screenStart, screenEnd);
        }
        return 0;
    }

    private static double ReadableAngle(System.Windows.Point start, System.Windows.Point end)
    {
        Vector direction = end - start;
        if (direction.Length <= 1e-6) return 0;
        double angle = Math.Atan2(direction.Y, direction.X) * 180 / Math.PI;
        if (angle > 90) angle -= 180;
        else if (angle < -90) angle += 180;
        return angle;
    }

    private void DrawGrid()
    {
        if (!_showGrid || View.ActualWidth <= 0 || View.ActualHeight <= 0) return;

        Vector origin = Origin;
        double modelAtScreenLeft = ToModel(new System.Windows.Point(0, 0)).X;
        double modelAtScreenRight = ToModel(new System.Windows.Point(View.ActualWidth, 0)).X;
        double left = Math.Min(modelAtScreenLeft, modelAtScreenRight);
        double right = Math.Max(modelAtScreenLeft, modelAtScreenRight);
        double bottom = (origin.Y - View.ActualHeight) / _scale;
        double top = origin.Y / _scale;
        DrawGridLines(_minorGridSpacing, left, right, bottom, top,
            new SolidColorBrush(Color.FromArgb(28, 190, 190, 190)), 1);
        DrawGridLines(_majorGridSpacing, left, right, bottom, top,
            new SolidColorBrush(Color.FromArgb(46, 190, 190, 190)), 1.2);
    }

    private void DrawGridLines(double step, double left, double right, double bottom, double top, Brush brush, double width)
    {
        double firstX = Math.Ceiling(left / step);
        double lastX = Math.Floor(right / step);
        double firstY = Math.Ceiling(bottom / step);
        double lastY = Math.Floor(top / step);
        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            for (double index = firstX; index <= lastX; index++)
            {
                double x = index * step;
                context.BeginFigure(ToScreen(x, bottom), false, false);
                context.LineTo(ToScreen(x, top), true, false);
            }
            for (double index = firstY; index <= lastY; index++)
            {
                double y = index * step;
                context.BeginFigure(ToScreen(left, y), false, false);
                context.LineTo(ToScreen(right, y), true, false);
            }
        }
        geometry.Freeze();

        View.Children.Add(new System.Windows.Shapes.Path
        {
            Data = geometry,
            Stroke = brush,
            StrokeThickness = width,
            IsHitTestVisible = false
        });
    }

    private void OnGridToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not BlenderControls.BlenderToggleButton toggle) return;
        _showGrid = toggle.IsChecked;
        Redraw();
        if (!_loadingPreviewPreferences) SavePreviewPreferences();
    }

    private void OnLayoutModeToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not BlenderControls.BlenderToggleButton toggle) return;
        _layoutMode = toggle.IsChecked;
        if (_vm != null) _vm.IsLayoutMode = _layoutMode;
        Redraw();
        if (!_loadingPreviewPreferences) SavePreviewPreferences();
    }

    private void OnPreviewVisibilityToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not BlenderControls.BlenderToggleButton toggle) return;
        switch (toggle.Tag as string)
        {
            case "PointLabels": _showPointLabels = toggle.IsChecked; break;
            case "LinkLabels": _showLinkLabels = toggle.IsChecked; break;
            case "ShapeLabels": _showShapeLabels = toggle.IsChecked; break;
            case "PointCodes": _showPointCodes = toggle.IsChecked; break;
            case "LinkCodes": _showLinkCodes = toggle.IsChecked; break;
            case "ShapeCodes": _showShapeCodes = toggle.IsChecked; break;
            default: return;
        }
        Redraw();
        if (!_loadingPreviewPreferences) SavePreviewPreferences();
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        var settings = new SettingsWindow(_minorGridSpacing, _majorGridSpacing, _previewTextSize) { Owner = this };
        if (settings.ShowDialog() != true) return;
        _minorGridSpacing = settings.MinorGridSpacing;
        _majorGridSpacing = settings.MajorGridSpacing;
        _previewTextSize = settings.PreviewTextSize;
        Redraw();
        SavePreviewPreferences();
    }

    private void OnGraphEditorLoaded(object sender, RoutedEventArgs e)
    {
        if (_graphViewportRestored) return;

        _restoringGraphViewport = true;
        try
        {
            GraphViewportEditor.ViewportZoom = Math.Clamp(_graphViewportZoom, GraphViewportEditor.MinViewportZoom, GraphViewportEditor.MaxViewportZoom);
            GraphViewportEditor.ViewportLocation = new System.Windows.Point(_graphViewportX, _graphViewportY);
            _graphViewportRestored = true;
            var location = GraphViewportEditor.ViewportLocation;
            _graphViewportX = location.X;
            _graphViewportY = location.Y;
            _graphViewportZoom = GraphViewportEditor.ViewportZoom;
        }
        finally
        {
            _restoringGraphViewport = false;
        }

        SavePreviewPreferences();
    }

    private void OnGraphViewportUpdated(object sender, RoutedEventArgs e)
    {
        if (_loadingPreviewPreferences || _restoringGraphViewport || !_graphViewportRestored) return;

        CaptureGraphViewportPreferences();
    }

    private void OnGraphViewportLocationChanged(object? sender, EventArgs e)
    {
        if (_loadingPreviewPreferences || _restoringGraphViewport || !_graphViewportRestored) return;

        CaptureGraphViewportPreferences();
    }

    private void CaptureGraphViewportPreferences()
    {
        var location = GraphViewportEditor.ViewportLocation;
        _graphViewportX = location.X;
        _graphViewportY = location.Y;
        _graphViewportZoom = GraphViewportEditor.ViewportZoom;
        _graphViewportSaveTimer.Stop();
        _graphViewportSaveTimer.Start();
    }

    private void OnGraphViewportSaveTimerTick(object? sender, EventArgs e)
    {
        _graphViewportSaveTimer.Stop();
        SavePreviewPreferences();
    }

    private void OnFrameAll(object sender, RoutedEventArgs e)
    {
        if (View.ActualWidth <= 0 || View.ActualHeight <= 0)
        {
            Status.Text = "No preview geometry to frame";
            return;
        }

        var points = _result == null
            ? []
            : _result.Points.Concat(_result.AuxiliaryPoints).Select(point => (point.X, point.Y)).ToList();
        if (_vm != null)
            foreach (var profile in _vm.SurfaceProfiles.Where(profile => profile.IsEnabled ||
                         string.Equals(profile.Name, _vm.EditingSurfaceName, StringComparison.OrdinalIgnoreCase)))
            {
                if (profile.Vertices.Count > 0)
                    points.AddRange(profile.Vertices.Select(vertex => (vertex.X, vertex.Y)));
                else
                    points.Add((0, profile.Value));
            }
        if (points.Count == 0)
        {
            Status.Text = "No preview geometry to frame";
            return;
        }

        double minX = points.Min(point => point.X);
        double maxX = points.Max(point => point.X);
        double minY = points.Min(point => point.Y);
        double maxY = points.Max(point => point.Y);
        double width = Math.Max(maxX - minX, 1e-6);
        double height = Math.Max(maxY - minY, 1e-6);
        double margin = Math.Max(100, _previewTextSize * 4);
        double availableWidth = Math.Max(View.ActualWidth - margin * 2, 1);
        double availableHeight = Math.Max(View.ActualHeight - margin * 2, 1);
        _scale = Math.Clamp(Math.Min(availableWidth / width, availableHeight / height), 5, 2000);

        double centerX = (minX + maxX) / 2;
        double centerY = (minY + maxY) / 2;
        _panX = View.ActualWidth / 2 - 60 - centerX * _scale;
        _panY = centerY * _scale;
        Redraw();
        SavePreviewPreferences();
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;

        ModifierKeys modifiers = Keyboard.Modifiers;
        if (_vm != null && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) ==
            (ModifierKeys.Control | ModifierKeys.Alt) && TryFindTargetGuide(e.GetPosition(View), out TargetParameterVm? targetToDelete))
        {
            _vm.DeleteTarget(targetToDelete!.Name);
            _selectedSurfaceVertexId = null;
            e.Handled = true;
            return;
        }

        if (_vm?.IsSurfaceEditMode == true)
        {
            if ((modifiers & ModifierKeys.Alt) != 0)
            {
                if (TryFindSurfaceVertex(e.GetPosition(View), out Guid vertexToDelete))
                {
                    _vm.RemoveSurfaceVertex(vertexToDelete);
                    _selectedSurfaceVertexId = null;
                }
                e.Handled = true;
                return;
            }

            if (e.OriginalSource is Ellipse { Tag: SurfaceHandleTag handle })
            {
                _selectedSurfaceVertexId = handle.VertexId;
                _surfaceDraggingTargetName = handle.TargetName;
                _surfaceDraggingVertexId = handle.VertexId;
                _surfaceDragMoved = false;
                View.Focus();
                View.CaptureMouse();
                Redraw();
            }
            else if (ReferenceEquals(e.OriginalSource, View))
            {
                var (surfaceX, surfaceY) = ToModel(e.GetPosition(View));
                _selectedSurfaceVertexId = _vm.AddSurfaceVertex(surfaceX, surfaceY);
                View.Focus();
                if (_selectedSurfaceVertexId != null) Redraw();
            }
            e.Handled = true;
            return;
        }

        if (_pickingShape != null && _graph != null && _result != null)
        {
            if (_shapePickMode == ShapePickMode.Area)
            {
                if (TryFindClosedArea(e.GetPosition(View), out string links, out string pickError))
                {
                    if (TryAssignShapeBoundary(_pickingShape, links.Split(',', StringSplitOptions.RemoveEmptyEntries)))
                    {
                        StopShapePick();
                        Status.Text = "Shape boundary assigned";
                    }
                    else
                    {
                        Status.Text = _vm?.Error ?? "Could not assign the selected links";
                    }
                }
                else
                {
                    Status.Text = pickError;
                }
            }
            else if (_shapePickMode == ShapePickMode.Links)
            {
                if (TryFindNearestLink(e.GetPosition(View), out string linkId))
                {
                    int existing = _pickedShapeLinks.FindIndex(id => string.Equals(id, linkId, StringComparison.OrdinalIgnoreCase));
                    if (existing >= 0) _pickedShapeLinks.RemoveAt(existing);
                    else _pickedShapeLinks.Add(linkId);
                    Redraw();
                    Status.Text = $"Selected {_pickedShapeLinks.Count} links. Apply or cancel from the Shape node.";
                }
                else
                {
                    Status.Text = "Click near a link to select it";
                }
            }
            e.Handled = true;
            return;
        }

        if ((modifiers & ModifierKeys.Control) != 0 && _vm?.IsSurfaceEditMode != true &&
            TryFindPreviewHit(e.OriginalSource, e.GetPosition(View), out PreviewHitTag previewHit))
        {
            SelectAndFocusPreviewElement(previewHit);
            e.Handled = true;
            return;
        }

        if (e.OriginalSource is Ellipse { Tag: PreviewHitTag { Kind: PreviewElementKind.Point } pointHit })
        {
            _dragging = pointHit.ElementId;
            View.CaptureMouse();
            return;
        }

        if (TryFindTargetGuide(e.GetPosition(View), out TargetParameterVm? targetToMove))
        {
            _targetGuideDraggingName = targetToMove!.Name;
            _targetGuideDraggingType = targetToMove.Type;
            _targetGuideDragMoved = false;
            var (startX, startY) = ToModel(e.GetPosition(View), isOffsetTargeted: targetToMove.Type == TargetParameterType.Offset);
            _targetGuideDragStartCursorValue = targetToMove.Type == TargetParameterType.Offset ? startX : startY;
            _targetGuideDragStartValue = targetToMove.Value;
            View.Cursor = targetToMove.Type == TargetParameterType.Offset ? Cursors.SizeWE : Cursors.SizeNS;
            View.Focus();
            View.CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_panning)
        {
            var position = e.GetPosition(View);
            _panX = _panStartX + position.X - _panStart.X;
            _panY = _panStartY + position.Y - _panStart.Y;
            Redraw();
            e.Handled = true;
            return;
        }

        if (_surfaceDraggingTargetName != null && _surfaceDraggingVertexId is Guid vertexId && _vm != null)
        {
            var (surfaceX, surfaceY) = ToModel(e.GetPosition(View));
            _surfaceDragMoved |= _vm.MoveSurfaceVertex(_surfaceDraggingTargetName, vertexId, surfaceX, surfaceY);
            e.Handled = true;
            return;
        }

        if (_targetGuideDraggingName != null && _targetGuideDraggingType is TargetParameterType targetType && _vm != null)
        {
            var (targetX, targetY) = ToModel(e.GetPosition(View), isOffsetTargeted: targetType == TargetParameterType.Offset);
            double cursorValue = targetType == TargetParameterType.Offset ? targetX : targetY;
            double targetValue = _targetGuideDragStartValue + cursorValue - _targetGuideDragStartCursorValue;
            _targetGuideDragMoved |= _vm.MoveTargetGuide(_targetGuideDraggingName, targetValue);
            e.Handled = true;
            return;
        }

        if (_dragging == null || _graph == null || _result == null)
        {
            if (_vm?.IsSurfaceEditMode != true && TryFindTargetGuide(e.GetPosition(View), out TargetParameterVm? hoverTarget))
                View.Cursor = hoverTarget!.Type == TargetParameterType.Offset ? Cursors.SizeWE : Cursors.SizeNS;
            else if (_vm?.IsSurfaceEditMode != true)
                View.Cursor = Cursors.Arrow;
            return;
        }

        bool isOffsetTargeted = _result.Points.FirstOrDefault(point => point.Name == _dragging)?.IsOffsetTargeted == true;
        var (x, y) = ToModel(e.GetPosition(View), isOffsetTargeted);
        var move = PointEditor.Move(_graph, _result, _dragging, x, y);
        if (move.Graph == null) { Status.Text = move.Message ?? ""; return; }

        _graph = move.Graph;
        _dirty = true;
        Redraw();
        _vm?.Reload(_graph);
        if (move.Message != null) Status.Text = move.Message;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_surfaceDraggingTargetName != null)
        {
            _surfaceDraggingTargetName = null;
            _surfaceDraggingVertexId = null;
            View.ReleaseMouseCapture();
            if (_surfaceDragMoved) _vm?.CommitSurfaceEdits();
            _surfaceDragMoved = false;
            e.Handled = true;
            return;
        }

        if (_targetGuideDraggingName != null)
        {
            _targetGuideDraggingName = null;
            _targetGuideDraggingType = null;
            View.ReleaseMouseCapture();
            if (_targetGuideDragMoved) _vm?.CommitTargetGuideEdits();
            _targetGuideDragMoved = false;
            View.Cursor = _vm?.IsSurfaceEditMode == true ? Cursors.Cross : Cursors.Arrow;
            e.Handled = true;
            return;
        }

        if (_dragging == null) return;
        _dragging = null;
        View.ReleaseMouseCapture();
        Save();
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;

        _panning = true;
        _panStart = e.GetPosition(View);
        _panStartX = _panX;
        _panStartY = _panY;
        View.Cursor = Cursors.ScrollAll;
        View.CaptureMouse();
        e.Handled = true;
    }

    private void OnConnectionPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || (Keyboard.Modifiers & ModifierKeys.Alt) == 0) return;
        if (sender is FrameworkElement { DataContext: ConnectionVm connection })
        {
            connection.DisconnectCommand.Execute(null);
            e.Handled = true;
        }
    }

    private System.Windows.Point _rightDown;

    // Double click on a group node (not on a field inside it) enters the group.
    private void OnNodePreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2) return;
        if (_vm == null || sender is not FrameworkElement { DataContext: NodeVm { IsGroup: true } node }) return;

        for (DependencyObject? current = e.OriginalSource as DependencyObject; current != null && current != sender;
             current = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (current is System.Windows.Controls.Primitives.TextBoxBase or System.Windows.Controls.Primitives.ButtonBase
                or System.Windows.Controls.Primitives.Selector || current.GetType().Namespace == "BlenderControls")
                return;

        e.Handled = true;
        string id = node.Id;
        Dispatcher.BeginInvoke(new Action(() => _vm?.EnterGroup(id)));
    }

    private NodeVm? _rightNode;

    private void OnToggleNodePalette(object sender, RoutedEventArgs e)
    {
        _nodePaletteExpanded = !_nodePaletteExpanded;
        NodePaletteColumn.Width = new GridLength(_nodePaletteExpanded ? 205 : 34);
        NodePaletteContents.Visibility = _nodePaletteExpanded ? Visibility.Visible : Visibility.Collapsed;
        NodePaletteArrow.Text = _nodePaletteExpanded ? "‹" : "›";
        NodePaletteHeaderText.Visibility = _nodePaletteExpanded ? Visibility.Visible : Visibility.Collapsed;
        NodePaletteToggleButton.ToolTip = _nodePaletteExpanded ? "Hide node palette" : "Show node palette";
    }

    private void OnAddNodeFromPalette(object sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not FrameworkElement { Tag: string kind }) return;
        _nodePaletteDragKind = null;
        var editorCenter = new System.Windows.Point(GraphViewportEditor.ActualWidth / 2, GraphViewportEditor.ActualHeight / 2);
        var graphCenter = GraphPositionAt(editorCenter);
        _vm.AddNodeAt(kind, graphCenter.X, graphCenter.Y);
    }

    private void OnNodePaletteItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        _nodePaletteDragKind = sender is FrameworkElement { Tag: string kind } && e.LeftButton == MouseButtonState.Pressed
            ? kind
            : null;
        _nodePaletteDragStart = e.GetPosition(this);
    }

    private void OnNodePaletteItemMouseMove(object sender, MouseEventArgs e)
    {
        if (_nodePaletteDragKind is not { } kind || e.LeftButton != MouseButtonState.Pressed) return;
        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _nodePaletteDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _nodePaletteDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _nodePaletteDragKind = null;
        var data = new DataObject(NodePaletteDataFormat, kind);
        DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
    }

    private void OnNodePaletteDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(NodePaletteDataFormat)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnNodePaletteDrop(object sender, DragEventArgs e)
    {
        if (_vm == null || !e.Data.GetDataPresent(NodePaletteDataFormat)) return;
        if (e.Data.GetData(NodePaletteDataFormat) is not string kind)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var graphPosition = GraphPositionAt(e.GetPosition(GraphViewportEditor));
        _vm.AddNodeAt(kind, graphPosition.X, graphPosition.Y);
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnParameterDragHandleMouseDown(object sender, MouseButtonEventArgs e)
    {
        _parameterDragSource = FindVisualAncestor<DataGridRow>(e.OriginalSource as DependencyObject)?.Item as ParamVm;
        _parameterDragStart = e.GetPosition(this);
    }

    private void OnParameterDragHandleMouseMove(object sender, MouseEventArgs e)
    {
        if (_parameterDragSource is not { } source || e.LeftButton != MouseButtonState.Pressed || sender is not DependencyObject handle) return;
        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _parameterDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _parameterDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _parameterDragSource = null;
        DragDrop.DoDragDrop(handle, source, DragDropEffects.Move);
    }

    private void OnParameterDragHandleMouseUp(object sender, MouseButtonEventArgs e) => _parameterDragSource = null;

    private void OnParameterGridDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ParamVm)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnParameterGridDrop(object sender, DragEventArgs e)
    {
        if (_vm == null || sender is not DataGrid grid || e.Data.GetData(typeof(ParamVm)) is not ParamVm source)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        _vm.MoveParameterTo(source.Name, GetRowInsertionIndex(grid, e));
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnTargetDragHandleMouseDown(object sender, MouseButtonEventArgs e)
    {
        _targetDragSource = FindVisualAncestor<DataGridRow>(e.OriginalSource as DependencyObject)?.Item as TargetParameterVm;
        _targetDragStart = e.GetPosition(this);
    }

    private void OnTargetDragHandleMouseMove(object sender, MouseEventArgs e)
    {
        if (_targetDragSource is not { } source || e.LeftButton != MouseButtonState.Pressed || sender is not DependencyObject handle) return;
        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _targetDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _targetDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _targetDragSource = null;
        DragDrop.DoDragDrop(handle, source, DragDropEffects.Move);
    }

    private void OnTargetDragHandleMouseUp(object sender, MouseButtonEventArgs e) => _targetDragSource = null;

    private void OnTargetGridDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(TargetParameterVm)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTargetGridDrop(object sender, DragEventArgs e)
    {
        if (_vm == null || sender is not DataGrid grid || e.Data.GetData(typeof(TargetParameterVm)) is not TargetParameterVm source)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        _vm.MoveTargetTo(source.Name, GetRowInsertionIndex(grid, e));
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private static int GetRowInsertionIndex(DataGrid grid, DragEventArgs e)
    {
        DataGridRow? row = FindVisualAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row == null) return grid.Items.Count;
        int index = grid.Items.IndexOf(row.Item);
        if (index < 0) return grid.Items.Count;
        return index + (e.GetPosition(row).Y >= row.ActualHeight / 2 ? 1 : 0);
    }

    private static T? FindVisualAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match) return match;
            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : current is FrameworkContentElement content ? content.Parent : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private System.Windows.Point GraphPositionAt(System.Windows.Point editorPosition)
    {
        var viewportTransform = GraphViewportEditor.ViewportTransform;
        return viewportTransform.Inverse.Transform(editorPosition);
    }

    private static NodeVm? NodeUnder(object? source)
    {
        DependencyObject? current = source as DependencyObject;
        while (current != null)
        {
            if (current is FrameworkElement { DataContext: NodeVm node }) return node;
            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : current is FrameworkContentElement content ? content.Parent : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    // Nodify captures the mouse on right-down (to pan), so the node never sees the release. Both ends are handled on the editor.
    private void OnEditorRightDown(object sender, MouseButtonEventArgs e)
    {
        _rightDown = e.GetPosition(this);
        _rightNode = NodeUnder(e.OriginalSource);
    }

    // Right click without dragging (dragging pans the graph) opens the node menu.
    private void OnEditorRightUp(object sender, MouseButtonEventArgs e)
    {
        var node = _rightNode;
        _rightNode = null;
        if (_vm == null || sender is not FrameworkElement editor) return;
        var up = e.GetPosition(this);
        if (Math.Abs(up.X - _rightDown.X) > 4 || Math.Abs(up.Y - _rightDown.Y) > 4) return;
        var graphPosition = GraphPositionAt(e.GetPosition(editor));

        bool inSelection = node != null && _vm.SelectedNodes.Count > 1 && _vm.SelectedNodes.Contains(node);
        var menu = new ContextMenu
        {
            PlacementTarget = editor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint
        };
        if (_vm.IsInGroup)
        {
            var exit = new MenuItem { Header = "Exit group" };
            exit.Click += (_, _) => _vm?.ExitGroupCommand.Execute(null);
            menu.Items.Add(exit);
        }

        var addNodeMenu = new MenuItem { Header = "Add node" };
        foreach (var category in NodeMenuDefinitions.GroupBy(definition => definition.Category))
        {
            var categoryItem = new MenuItem { Header = category.Key };
            foreach (var definition in category)
            {
                var item = new MenuItem
                {
                    Header = definition.Label,
                    ToolTip = definition.ToolTip,
                    Icon = new Image
                    {
                        Source = (ImageSource)FindResource(definition.IconKey),
                        Width = 18,
                        Height = 18,
                        Stretch = Stretch.Uniform
                    }
                };
                string kind = definition.Kind;
                item.Click += (_, _) => _vm?.AddNodeAt(kind, graphPosition.X, graphPosition.Y);
                categoryItem.Items.Add(item);
            }
            addNodeMenu.Items.Add(categoryItem);
        }
        menu.Items.Add(addNodeMenu);
        if (node != null) menu.Items.Add(new Separator());

        if (node?.IsGroup == true && !inSelection)
        {
            string id = node.Id;
            var enter = new MenuItem { Header = "Enter group" };
            enter.Click += (_, _) => _vm?.EnterGroup(id);
            var ungroup = new MenuItem { Header = "Ungroup" };
            ungroup.Click += (_, _) => _vm?.Ungroup(id);
            menu.Items.Add(enter);
            menu.Items.Add(ungroup);
        }
        else if (node != null)
        {
            var ids = inSelection ? _vm.SelectedNodes.OfType<NodeVm>().Select(n => n.Id).ToList() : new List<string> { node.Id };
            var group = new MenuItem { Header = ids.Count > 1 ? $"Group {ids.Count} nodes" : "Group" };
            group.Click += (_, _) => _vm?.GroupNodes(ids);
            menu.Items.Add(group);
        }
        if (node != null)
        {
            menu.Items.Add(new Separator());
            var delete = new MenuItem { Header = "Delete node" };
            delete.Click += (_, _) => _vm?.DeleteCommand.Execute(node.Id);
            menu.Items.Add(delete);
        }
        // Open after Nodify has finished handling the release.
        Dispatcher.BeginInvoke(new Action(() => menu.IsOpen = true), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnGraphPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || (Keyboard.Modifiers & ModifierKeys.Alt) == 0) return;

        DependencyObject? current = e.OriginalSource as DependencyObject;
        while (current != null)
        {
            if (current is FrameworkElement element)
            {
                if (element.DataContext is ConnectionVm connection)
                {
                    connection.DisconnectCommand.Execute(null);
                    e.Handled = true;
                    return;
                }

                if (element.DataContext is ConnectorVm { IsValuePort: true, IsConnected: true } connector)
                {
                    ConnectionVm? attached = _vm?.Connections.FirstOrDefault(candidate =>
                        ReferenceEquals(candidate.Source, connector) || ReferenceEquals(candidate.Target, connector));
                    if (attached != null)
                    {
                        attached.DisconnectCommand.Execute(null);
                        e.Handled = true;
                        return;
                    }
                }
            }

            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : current is FrameworkContentElement content
                    ? content.Parent
                    : LogicalTreeHelper.GetParent(current);
        }
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !_panning) return;

        _panning = false;
        View.ReleaseMouseCapture();
        View.Cursor = Cursors.Arrow;
        SavePreviewPreferences();
        e.Handled = true;
    }

    private void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_surfaceDraggingTargetName != null)
        {
            _surfaceDraggingTargetName = null;
            _surfaceDraggingVertexId = null;
            if (_surfaceDragMoved) _vm?.CommitSurfaceEdits();
            _surfaceDragMoved = false;
        }
        if (_targetGuideDraggingName != null)
        {
            _targetGuideDraggingName = null;
            _targetGuideDraggingType = null;
            if (_targetGuideDragMoved) _vm?.CommitTargetGuideEdits();
            _targetGuideDragMoved = false;
            View.Cursor = _vm?.IsSurfaceEditMode == true ? Cursors.Cross : Cursors.Arrow;
        }
        if (!_panning) return;
        _panning = false;
        View.Cursor = Cursors.Arrow;
        SavePreviewPreferences();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _graphViewportSaveTimer.Stop();
        _graphViewportLocationDescriptor?.RemoveValueChanged(GraphViewportEditor, OnGraphViewportLocationChanged);
        SavePreviewPreferences(showError: true);
    }

    private void Save()
    {
        if (!_dirty || _graph == null || _path == null) return;
        try
        {
            File.WriteAllText(_path, GraphJson.Save(_graph));
            _dirty = false;
            Status.Text = $"Saved {_path}. {WritePkt()}";
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
    }

    // The .pkt goes next to the JSON; Civil 3D links to it and updates it with Update All Subassemblies.
    private string WritePkt()
    {
        string pkt = Path.ChangeExtension(_path!, ".pkt");
        try
        {
            string name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(pkt), "[^A-Za-z0-9_]", "_");
            if (char.IsAsciiDigit(name[0])) name = "_" + name;
            byte[] bytes = PktWriter.Write(_graph!, name);
            string temp = pkt + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, pkt, overwrite: true); // never leave a half-written file for Civil 3D
            return $"Wrote {Path.GetFileName(pkt)}";
        }
        catch (PktNotSupportedException ex)
        {
            return $"No .pkt: {ex.Issues[0]}" + (ex.Issues.Count > 1 ? $" (+{ex.Issues.Count - 1} more)" : "");
        }
        catch (Exception ex)
        {
            return $"No .pkt: {ex.Message}";
        }
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var anchor = e.GetPosition(View);
        var (anchorModelX, anchorModelY) = ToModel(anchor);
        _scale = Math.Clamp(_scale * (e.Delta > 0 ? 1.15 : 1 / 1.15), 5, 2000);
        double horizontalDirection = IsPreviewMirrored ? -1 : 1;
        _panX = anchor.X - 60 - horizontalDirection * anchorModelX * _scale;
        _panY = anchor.Y + anchorModelY * _scale - View.ActualHeight / 2;
        Redraw();
        SavePreviewPreferences();
    }

    private void OnSize(object sender, SizeChangedEventArgs e) => Redraw();

    private void BeginShapeAreaPick(string nodeId)
    {
        _pickingShape = nodeId;
        _shapePickMode = ShapePickMode.Area;
        _pickedShapeLinks.Clear();
        _vm?.SetShapePickState(nodeId, false);
        View.Focus();
        Status.Text = "Click inside a closed link area";
    }

    private void BeginShapeLinksPick(string nodeId)
    {
        _pickingShape = nodeId;
        _shapePickMode = ShapePickMode.Links;
        _pickedShapeLinks.Clear();
        _vm?.SetShapePickState(nodeId, true);
        View.Focus();
        Redraw();
        Status.Text = "Click links to select the Shape boundary; apply when finished";
    }

    private void FinishShapeLinksPick(string nodeId)
    {
        if (_pickingShape != nodeId || _shapePickMode != ShapePickMode.Links) return;
        if (!IsClosedLinkSelection())
        {
            Status.Text = "Select links that form one closed boundary before applying";
            return;
        }

        if (!TryAssignShapeBoundary(nodeId, _pickedShapeLinks))
        {
            Status.Text = _vm?.Error ?? "Could not assign the selected links";
            return;
        }
        StopShapePick();
        Status.Text = "Shape boundary assigned";
    }

    private bool TryAssignShapeBoundary(string nodeId, IEnumerable<string> linkIds)
    {
        if (_vm == null) return false;
        return _vm.ApplyShapeBoundary(nodeId, linkIds.ToList());
    }

    private void ShowLinkList(string nodeId, string field)
    {
        if (_vm == null || _graph == null) return;
        List<GraphEditor.LinkChoice> choices;
        try { choices = GraphEditor.LinksBefore(_graph, nodeId); }
        catch (Exception ex) { Status.Text = ex.Message; return; }

        Node? node = GraphEditor.AllNodes(_graph.Nodes).FirstOrDefault(candidate => candidate.Id == nodeId);
        string currentLinks = node switch
        {
            ShapeNode shape => shape.Links,
            OffsetGeometryNode offset => offset.Links,
            LoopGeometryNode loop => loop.Links,
            _ => ""
        };
        var current = currentLinks.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dialog = new LinkPickerWindow(nodeId, choices, current) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        bool applied = node is ShapeNode
            ? _vm.ApplyShapeBoundary(nodeId, dialog.SelectedIds)
            : _vm.ApplyLinkList(nodeId, field, dialog.SelectedIds);
        Status.Text = applied ? node is ShapeNode ? "Shape boundary assigned" : "Links selected" : _vm.Error;
    }

    private void CancelShapePick(string nodeId)
    {
        if (_pickingShape != nodeId) return;
        StopShapePick();
        Status.Text = "Shape link selection cancelled";
    }

    private void StopShapePick()
    {
        string? nodeId = _pickingShape;
        _pickingShape = null;
        _shapePickMode = null;
        _pickedShapeLinks.Clear();
        _vm?.SetShapePickState(null, false);
        if (nodeId != null) Redraw();
    }

    private void OnViewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm?.IsSurfaceEditMode == true)
        {
            if (e.Key == Key.Escape)
            {
                _vm.ToggleSurfaceEditMode();
                e.Handled = true;
                return;
            }
            if (e.Key is Key.Delete or Key.Back && _selectedSurfaceVertexId is Guid vertexId)
            {
                _vm.RemoveSurfaceVertex(vertexId);
                _selectedSurfaceVertexId = null;
                View.Focus();
                e.Handled = true;
                return;
            }
        }

        if (e.Key != Key.Escape || _pickingShape == null) return;
        StopShapePick();
        Status.Text = "Shape picking cancelled";
        e.Handled = true;
    }

    private void OnSurfaceEditButtonClick(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        if (!_vm.IsSurfaceEditMode && _pickingShape != null) StopShapePick();
        _vm.ToggleSurfaceEditMode();
        if (_vm.IsSurfaceEditMode)
        {
            _selectedSurfaceVertexId = null;
            View.Focus();
        }
    }

    private void OnTargetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm?.IsSurfaceEditMode != true) _selectedSurfaceVertexId = null;
    }

    private void OnGraphVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GraphVm.Selected))
        {
            _highlightedGraphNodeId = _vm?.Selected?.Id;
            _highlightedPreviewElement = null;
            Redraw();
        }

        if (e.PropertyName == nameof(GraphVm.IsSurfaceEditMode))
        {
            if (_vm?.IsSurfaceEditMode != true) _selectedSurfaceVertexId = null;
            if (!_panning) View.Cursor = _vm?.IsSurfaceEditMode == true ? Cursors.Cross : Cursors.Arrow;
            Redraw();
        }
    }

    private bool TryFindNearestLink(System.Windows.Point screenPoint, out string linkId)
    {
        linkId = "";
        if (_result == null) return false;
        var points = ResultPointsByName();
        double bestDistance = 11;
        foreach (var reference in ResultLinkReferences())
        {
            if (!points.TryGetValue(reference.Link.Start, out var start) ||
                !points.TryGetValue(reference.Link.End, out var end)) continue;
            var path = new List<CorePoint> { start };
            if (reference.Link.PathPoints is { Count: > 0 }) path.AddRange(reference.Link.PathPoints);
            path.Add(end);
            for (int i = 0; i < path.Count - 1; i++)
            {
                double distance = DistanceToSegment(screenPoint, ToScreen(path[i]), ToScreen(path[i + 1]));
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                linkId = reference.Id;
            }
        }
        return linkId.Length > 0;
    }

    private bool IsClosedLinkSelection()
    {
        if (_pickedShapeLinks.Count < 3) return false;
        var selected = ResultLinkReferences()
            .Where(reference => _pickedShapeLinks.Contains(reference.Id, StringComparer.OrdinalIgnoreCase))
            .Select(reference => reference.Link)
            .ToList();
        if (selected.Count != _pickedShapeLinks.Count) return false;

        var degrees = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in selected)
        {
            degrees[link.Start] = degrees.GetValueOrDefault(link.Start) + 1;
            degrees[link.End] = degrees.GetValueOrDefault(link.End) + 1;
        }
        if (degrees.Values.Any(degree => degree != 2)) return false;

        var reached = new HashSet<int> { 0 };
        var pending = new Queue<int>();
        pending.Enqueue(0);
        while (pending.TryDequeue(out int current))
        {
            for (int i = 0; i < selected.Count; i++)
            {
                if (reached.Contains(i)) continue;
                if (SharesEndpoint(selected[current], selected[i]))
                {
                    reached.Add(i);
                    pending.Enqueue(i);
                }
            }
        }
        return reached.Count == selected.Count;
    }

    private static bool SharesEndpoint(CoreLink first, CoreLink second) =>
        string.Equals(first.Start, second.Start, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(first.Start, second.End, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(first.End, second.Start, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(first.End, second.End, StringComparison.OrdinalIgnoreCase);

    private static double DistanceToSegment(System.Windows.Point point, System.Windows.Point start, System.Windows.Point end)
    {
        Vector segment = end - start;
        double lengthSquared = segment.LengthSquared;
        if (lengthSquared <= 1e-9) return (point - start).Length;
        double t = Math.Clamp(Vector.Multiply(point - start, segment) / lengthSquared, 0, 1);
        return (point - (start + t * segment)).Length;
    }

    private sealed record HalfEdge(string From, string To, string LinkId);

    private bool TryFindClosedArea(System.Windows.Point screenPoint, out string links, out string error)
    {
        links = "";
        error = "no closed area found";
        if (_result == null || _graph == null || _pickingShape == null) return false;

        System.Windows.Point pickedPoint = screenPoint;
        HashSet<string> linksOnShapePath;
        try
        {
            linksOnShapePath = GraphEditor.LinksBefore(_graph, _pickingShape)
                .Select(choice => choice.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        var points = ResultPointsByName().ToDictionary(
            pair => pair.Key,
            pair =>
            {
                System.Windows.Point screen = ToScreen(pair.Value);
                return new CorePoint(pair.Value.Name, screen.X, screen.Y, pair.Value.Code);
            },
            StringComparer.OrdinalIgnoreCase);
        var allLinkReferences = ResultLinkReferences();
        if (allLinkReferences.Count != _result.Links.Count) return false;
        var linkReferences = allLinkReferences
            .Where(reference => linksOnShapePath.Contains(reference.Id)).ToList();
        if (linkReferences.Count == 0) return false;
        foreach (var reference in linkReferences)
            if (reference.Link.PathPoints is { Count: > 0 })
                foreach (CorePoint pathPoint in reference.Link.PathPoints)
                {
                    System.Windows.Point screen = ToScreen(pathPoint);
                    points.TryAdd(pathPoint.Name, new CorePoint(pathPoint.Name, screen.X, screen.Y, pathPoint.Code));
                }
        IReadOnlyList<ShapeAreaPicker.ClosedBoundary> closedBoundaries = ShapeAreaPicker.FindClosedBoundaries(linkReferences, points);
        ShapeAreaPicker.PickResult pick = ShapeAreaPicker.PickBoundary(
            linkReferences, points, pickedPoint.X, pickedPoint.Y);
        bool useFacePicking = ShapeAreaPicker.HasIntersectingBoundaries(closedBoundaries) ||
            pick.Status != ShapeAreaPicker.PickStatus.Found;
        if (!useFacePicking && pick.LinkIds.Count >= 3)
        {
            links = string.Join(",", pick.LinkIds);
            return true;
        }

        var halfEdges = new List<HalfEdge>();
        foreach (var reference in linkReferences)
        {
            CoreLink link = reference.Link;
            if (!points.ContainsKey(link.Start) || !points.ContainsKey(link.End)) return false;
            var path = new List<string> { link.Start };
            if (link.PathPoints is { Count: > 0 })
                foreach (CorePoint pathPoint in link.PathPoints)
                {
                    points.TryAdd(pathPoint.Name, new CorePoint(pathPoint.Name,
                        ToScreen(pathPoint).X, ToScreen(pathPoint).Y, pathPoint.Code));
                    path.Add(pathPoint.Name);
                }
            path.Add(link.End);
            if (path.Count > 2 && points.TryGetValue(path[0], out CorePoint? firstPoint) &&
                points.TryGetValue(path[^1], out CorePoint? lastPoint) &&
                new Vector(firstPoint.X - lastPoint.X, firstPoint.Y - lastPoint.Y).Length <= 1e-6)
                path[^1] = path[0];
            for (int i = 0; i < path.Count - 1; i++)
            {
                if (string.Equals(path[i], path[i + 1], StringComparison.OrdinalIgnoreCase)) continue;
                halfEdges.Add(new HalfEdge(path[i], path[i + 1], reference.Id));
                halfEdges.Add(new HalfEdge(path[i + 1], path[i], reference.Id));
            }
        }

        var outgoing = halfEdges.GroupBy(e => e.From).ToDictionary(
            group => group.Key,
            group => group.OrderBy(e => Math.Atan2(points[e.To].Y - points[e.From].Y, points[e.To].X - points[e.From].X)).ToList(),
            StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<HalfEdge>();
        double bestArea = double.PositiveInfinity;
        List<string>? best = null;

        foreach (var start in halfEdges)
        {
            if (!visited.Add(start)) continue;
            var polygon = new List<CorePoint>();
            var faceLinks = new List<string>();
            var current = start;
            bool closed = false;
            for (int step = 0; step <= halfEdges.Count; step++)
            {
                if (!points.TryGetValue(current.From, out var point) || !outgoing.TryGetValue(current.To, out var nextEdges)) break;
                polygon.Add(point);
                faceLinks.Add(current.LinkId);

                int reverse = nextEdges.FindIndex(edge => edge.To == current.From && edge.LinkId == current.LinkId);
                if (reverse < 0) break;
                current = nextEdges[(reverse - 1 + nextEdges.Count) % nextEdges.Count];
                if (current == start) { closed = true; break; }
                visited.Add(current);
            }

            if (!closed || polygon.Count < 3 || faceLinks.Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2) continue;
            double area = Math.Abs(SignedArea(polygon));
            if (area <= 1e-9 || area >= bestArea || !Inside(polygon, pickedPoint.X, pickedPoint.Y)) continue;
            bestArea = area;
            best = faceLinks;
        }

        if (best == null)
        {
            error = pick.Status == ShapeAreaPicker.PickStatus.PointOutside
                ? "picked point is not inside a closed area"
                : "no closed area found";
            return false;
        }
        links = string.Join(",", best.Distinct());
        return true;
    }

    private List<(string Id, CoreLink Link)> ResultLinkReferences()
    {
        if (_graph == null || _result == null) return new();
        if (_result.LinkIds.Count == _result.Links.Count)
            return _result.Links.Zip(_result.LinkIds, (link, id) => (id, link)).ToList();

        //var ids = _graph.Nodes
        var ids = GraphEditor.Flatten(_graph).Nodes
            .Where(n => n is LinkNode and not AuxiliaryLinkNode || n is PointNode { LinkCode: not null } and not AuxiliaryPointNode)
            .Select(n => n.Id)
            .ToList();
        return _result.Links.Zip(ids, (link, id) => (id, link)).ToList();
    }

    private Dictionary<string, CorePoint> ResultPointsByName()
    {
        var points = _result == null
            ? new Dictionary<string, CorePoint>()
            : _result.Points.Concat(_result.AuxiliaryPoints).Concat(_result.AuxiliaryLinkPoints).ToDictionary(point => point.Name);
        points.TryAdd("Origin", new CorePoint("Origin", 0, 0, null));
        points.TryAdd("", new CorePoint("", 0, 0, null));
        return points;
    }

    private static double SignedArea(IReadOnlyList<CorePoint> polygon)
    {
        double area = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            area += a.X * b.Y - b.X * a.Y;
        }
        return area / 2;
    }

    private static bool Inside(IReadOnlyList<CorePoint> polygon, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }
}