using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BlenderControls;

/// <summary>Compact checkbox with a rounded box and a label.</summary>
public partial class BlenderCheckBox : UserControl
{
    public static readonly DependencyProperty ShortNameProperty = DependencyProperty.Register(
        nameof(ShortName), typeof(string), typeof(BlenderCheckBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderCheckBox)d).UpdateText()));

    public static readonly DependencyProperty LongNameProperty = DependencyProperty.Register(
        nameof(LongName), typeof(string), typeof(BlenderCheckBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderCheckBox)d).UpdateToolTip()));

    public static readonly DependencyProperty IsCheckedProperty = DependencyProperty.Register(
        nameof(IsChecked), typeof(bool), typeof(BlenderCheckBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((BlenderCheckBox)d).OnIsCheckedChanged()));

    public static readonly RoutedEvent CheckedChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(CheckedChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(BlenderCheckBox));

    public string ShortName { get => (string)GetValue(ShortNameProperty); set => SetValue(ShortNameProperty, value); }
    public string LongName { get => (string)GetValue(LongNameProperty); set => SetValue(LongNameProperty, value); }
    public bool IsChecked { get => (bool)GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }

    public event RoutedEventHandler CheckedChanged
    {
        add => AddHandler(CheckedChangedEvent, value);
        remove => RemoveHandler(CheckedChangedEvent, value);
    }

    public BlenderCheckBox()
    {
        InitializeComponent();
        UpdateText();
        UpdateToolTip();
    }

    private void UpdateText()
    {
        if (LabelText is not null) LabelText.Text = ShortName;
    }

    private void UpdateToolTip() =>
        ToolTip = string.IsNullOrWhiteSpace(LongName) ? null : LongName;

    private void OnIsCheckedChanged() => RaiseEvent(new RoutedEventArgs(CheckedChangedEvent, this));

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        SetCurrentValue(IsCheckedProperty, !IsChecked);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Space or Key.Enter)
        {
            SetCurrentValue(IsCheckedProperty, !IsChecked);
            e.Handled = true;
        }
    }
}
