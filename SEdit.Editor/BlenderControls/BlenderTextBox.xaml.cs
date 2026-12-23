using System.Windows;
using System.Windows.Controls;

namespace BlenderControls;

/// <summary>Compact labelled text editor styled consistently with Blender controls.</summary>
public partial class BlenderTextBox : UserControl
{
    public static readonly DependencyProperty ShortNameProperty = DependencyProperty.Register(
        nameof(ShortName), typeof(string), typeof(BlenderTextBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderTextBox)d).UpdateLabel()));

    public static readonly DependencyProperty LongNameProperty = DependencyProperty.Register(
        nameof(LongName), typeof(string), typeof(BlenderTextBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderTextBox)d).UpdateToolTip()));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(BlenderTextBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public string ShortName { get => (string)GetValue(ShortNameProperty); set => SetValue(ShortNameProperty, value); }
    public string LongName { get => (string)GetValue(LongNameProperty); set => SetValue(LongNameProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public BlenderTextBox()
    {
        InitializeComponent();
        UpdateLabel();
        UpdateToolTip();
    }

    private void UpdateLabel()
    {
        if (LabelText is null) return;
        LabelText.Text = ShortName;
        LabelText.Visibility = string.IsNullOrEmpty(ShortName) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateToolTip() => ToolTip = string.IsNullOrWhiteSpace(LongName) ? null : LongName;
}
