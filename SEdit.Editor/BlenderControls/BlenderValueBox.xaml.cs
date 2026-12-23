using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Threading;
using SEdit.Editor;

namespace BlenderControls;

/// <summary>Compact numeric field with click-to-edit and horizontal drag scrubbing.</summary>
public partial class BlenderValueBox : UserControl
{
    public static readonly DependencyProperty ShortNameProperty = DependencyProperty.Register(
        nameof(ShortName), typeof(string), typeof(BlenderValueBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderValueBox)d).UpdateDisplay()));

    public static readonly DependencyProperty LongNameProperty = DependencyProperty.Register(
        nameof(LongName), typeof(string), typeof(BlenderValueBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderValueBox)d).UpdateToolTip()));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(BlenderValueBox),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((BlenderValueBox)d).UpdateDisplay(), CoerceValue));

    public static readonly DependencyProperty TextValueProperty = DependencyProperty.Register(
        nameof(TextValue), typeof(string), typeof(BlenderValueBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((BlenderValueBox)d).UpdateDisplay()));

    public static readonly DependencyProperty SuggestionProviderProperty = DependencyProperty.Register(
        nameof(SuggestionProvider), typeof(SuggestProvider), typeof(BlenderValueBox));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(BlenderValueBox),
        new PropertyMetadata(double.NegativeInfinity, OnRangeChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(BlenderValueBox),
        new PropertyMetadata(double.PositiveInfinity, OnRangeChanged));

    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step), typeof(double), typeof(BlenderValueBox), new PropertyMetadata(0.01));

    public static readonly DependencyProperty StringFormatProperty = DependencyProperty.Register(
        nameof(StringFormat), typeof(string), typeof(BlenderValueBox),
        new PropertyMetadata("0.000", (d, _) => ((BlenderValueBox)d).UpdateDisplay()));

    public static readonly DependencyProperty SuffixProperty = DependencyProperty.Register(
        nameof(Suffix), typeof(string), typeof(BlenderValueBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderValueBox)d).UpdateDisplay()));

    private static readonly DependencyPropertyKey IsEditingPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsEditing), typeof(bool), typeof(BlenderValueBox), new PropertyMetadata(false));

    public static readonly DependencyProperty IsEditingProperty = IsEditingPropertyKey.DependencyProperty;

    public string ShortName { get => (string)GetValue(ShortNameProperty); set => SetValue(ShortNameProperty, value); }
    public string LongName { get => (string)GetValue(LongNameProperty); set => SetValue(LongNameProperty, value); }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string? TextValue { get => (string?)GetValue(TextValueProperty); set => SetValue(TextValueProperty, value); }
    public SuggestProvider? SuggestionProvider { get => (SuggestProvider?)GetValue(SuggestionProviderProperty); set => SetValue(SuggestionProviderProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public string StringFormat { get => (string)GetValue(StringFormatProperty); set => SetValue(StringFormatProperty, value); }
    public string Suffix { get => (string)GetValue(SuffixProperty); set => SetValue(SuffixProperty, value); }
    public bool IsEditing => (bool)GetValue(IsEditingProperty);
    public string CommittedText { get; private set; } = "";
    public event EventHandler? TextCommitted;

    private Point _pressPoint;
    private double _pressValue;
    private bool _pressed;
    private bool _dragged;
    private const double DragThreshold = 3.0;

    public BlenderValueBox()
    {
        InitializeComponent();
        UpdateDisplay();
        UpdateToolTip();
    }

    private static object CoerceValue(DependencyObject d, object baseValue)
    {
        var box = (BlenderValueBox)d;
        double value = (double)baseValue;
        return double.IsFinite(value) ? Math.Clamp(value, box.Minimum, box.Maximum) : box.Value;
    }

    private static void OnRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        d.CoerceValue(ValueProperty);

    private void UpdateDisplay()
    {
        if (LabelText is null) return;
        LabelText.Text = ShortName;
        if (TextValue is not null)
        {
            ValueText.Text = TryParseTextValue(TextValue, out double parsed)
                ? parsed.ToString(StringFormat, CultureInfo.CurrentCulture) + Suffix
                : TextValue + Suffix;
        }
        else
        {
            ValueText.Text = Value.ToString(StringFormat, CultureInfo.CurrentCulture) + Suffix;
        }
    }

    private static bool TryParseTextValue(string text, out double value) =>
        (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
         double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value);

    private void UpdateToolTip() =>
        Chrome.ToolTip = string.IsNullOrWhiteSpace(LongName) ? null : LongName;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsEditing) return;
        _pressed = true;
        _dragged = false;
        _pressPoint = e.GetPosition(this);
        if (TextValue is null)
        {
            _dragCanScrub = true;
            _pressValue = Value;
        }
        else
        {
            _dragCanScrub = TryParseTextValue(TextValue, out _pressValue);
            if (!_dragCanScrub) _pressValue = Value;
        }
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed || !_dragCanScrub || e.LeftButton != MouseButtonState.Pressed) return;
        double dx = e.GetPosition(this).X - _pressPoint.X;
        if (!_dragged && Math.Abs(dx) < DragThreshold) return;
        _dragged = true;
        double fine = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.1 : 1.0;
        double newValue = _pressValue + dx * Step * fine;
        if (TextValue is not null)
        {
            TextValue = newValue.ToString("R", CultureInfo.InvariantCulture);
            CommitBinding(TextValueProperty);
        }
        else
        {
            Value = newValue;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_pressed) return;
        _pressed = false;
        ReleaseMouseCapture();
        if (_dragged) CommitBinding(TextValue is null ? ValueProperty : TextValueProperty);
        else BeginEdit();
        e.Handled = true;
    }

    private void BeginEdit()
    {
        if (IsEditing) return;
        SetValue(IsEditingPropertyKey, true);
        Editor.Text = TextValue ?? Value.ToString("R", CultureInfo.CurrentCulture);
        DisplayLayer.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        Mouse.Capture(this, CaptureMode.SubTree);
        AddHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent, new MouseButtonEventHandler(OnMouseDownOutside));
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            Editor.Focus();
            Editor.SelectAll();
        });
    }

    private void EndEdit()
    {
        if (!IsEditing) return;
        SetValue(IsEditingPropertyKey, false);
        RemoveHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent, new MouseButtonEventHandler(OnMouseDownOutside));
        if (Mouse.Captured == this) ReleaseMouseCapture();
        Editor.Visibility = Visibility.Collapsed;
        DisplayLayer.Visibility = Visibility.Visible;
    }

    private void CommitEdit()
    {
        if (!IsEditing) return;
        string text = Editor.Text.Trim();
        if (!string.IsNullOrEmpty(Suffix)) text = text.Replace(Suffix.Trim(), string.Empty).Trim();
        EndEdit();
        if (TryParseTextValue(text, out double parsed))
        {
            if (TextValue is not null)
            {
                TextValue = parsed.ToString("R", CultureInfo.InvariantCulture);
                CommitBinding(TextValueProperty);
            }
            else
            {
                Value = parsed;
                CommitBinding(ValueProperty);
            }
        }
        else if (TextValue is not null)
        {
            TextValue = text;
            CommitBinding(TextValueProperty);
        }
        else
        {
            CommittedText = text;
            TextCommitted?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool _dragCanScrub = true;

    private void CommitBinding(DependencyProperty property) => GetBindingExpression(property)?.UpdateSource();

    private void OnMouseDownOutside(object sender, MouseButtonEventArgs e) => CommitEdit();

    private void Editor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                CommitEdit();
                e.Handled = true;
                break;
            case Key.Escape:
                EndEdit();
                e.Handled = true;
                break;
        }
    }

    private void Editor_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitEdit();
}
