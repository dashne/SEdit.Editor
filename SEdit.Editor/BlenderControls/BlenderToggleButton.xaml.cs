using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BlenderControls;

/// <summary>Which corners are rounded, so neighbouring buttons form one segmented strip.</summary>
public enum SegmentPosition { Single, Left, Middle, Right }

/// <summary>
/// Blender-style toggle button. Shows text, an image, or both. Blue when checked.
/// Give several buttons in the same parent the same GroupName to make them mutually
/// exclusive; without GroupName each toggles on its own.
/// </summary>
public partial class BlenderToggleButton : UserControl
{
    public static readonly DependencyProperty ShortNameProperty = DependencyProperty.Register(
        nameof(ShortName), typeof(string), typeof(BlenderToggleButton),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderToggleButton)d).UpdateContent()));

    public static readonly DependencyProperty LongNameProperty = DependencyProperty.Register(
        nameof(LongName), typeof(string), typeof(BlenderToggleButton),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderToggleButton)d).UpdateToolTip()));

    public static readonly DependencyProperty ImageSourceProperty = DependencyProperty.Register(
        nameof(ImageSource), typeof(ImageSource), typeof(BlenderToggleButton),
        new PropertyMetadata(null, (d, _) => ((BlenderToggleButton)d).UpdateContent()));

    public static readonly DependencyProperty ImageSizeProperty = DependencyProperty.Register(
        nameof(ImageSize), typeof(double), typeof(BlenderToggleButton),
        new PropertyMetadata(16.0, (d, _) => ((BlenderToggleButton)d).UpdateContent()));

    public static readonly DependencyProperty IsCheckedProperty = DependencyProperty.Register(
        nameof(IsChecked), typeof(bool), typeof(BlenderToggleButton),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((BlenderToggleButton)d).OnIsCheckedChanged((bool)e.NewValue)));

    public static readonly DependencyProperty GroupNameProperty = DependencyProperty.Register(
        nameof(GroupName), typeof(string), typeof(BlenderToggleButton), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        nameof(Position), typeof(SegmentPosition), typeof(BlenderToggleButton),
        new PropertyMetadata(SegmentPosition.Single, (d, _) => ((BlenderToggleButton)d).UpdateCorners()));

    public static readonly DependencyProperty ButtonCornerRadiusProperty = DependencyProperty.Register(
        nameof(ButtonCornerRadius), typeof(CornerRadius), typeof(BlenderToggleButton),
        new PropertyMetadata(new CornerRadius(4)));

    public static readonly RoutedEvent CheckedChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(CheckedChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(BlenderToggleButton));

    public string ShortName { get => (string)GetValue(ShortNameProperty); set => SetValue(ShortNameProperty, value); }
    public string LongName { get => (string)GetValue(LongNameProperty); set => SetValue(LongNameProperty, value); }
    public ImageSource? ImageSource { get => (ImageSource?)GetValue(ImageSourceProperty); set => SetValue(ImageSourceProperty, value); }
    public double ImageSize { get => (double)GetValue(ImageSizeProperty); set => SetValue(ImageSizeProperty, value); }
    public bool IsChecked { get => (bool)GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }
    public string GroupName { get => (string)GetValue(GroupNameProperty); set => SetValue(GroupNameProperty, value); }
    public SegmentPosition Position { get => (SegmentPosition)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public CornerRadius ButtonCornerRadius { get => (CornerRadius)GetValue(ButtonCornerRadiusProperty); private set => SetValue(ButtonCornerRadiusProperty, value); }

    public event RoutedEventHandler CheckedChanged
    {
        add => AddHandler(CheckedChangedEvent, value);
        remove => RemoveHandler(CheckedChangedEvent, value);
    }

    public BlenderToggleButton()
    {
        InitializeComponent();
        UpdateContent();
        UpdateToolTip();
        UpdateCorners();
    }

    private void UpdateContent()
    {
        if (LabelText is null) return;

        bool hasText = !string.IsNullOrEmpty(ShortName);
        bool hasImage = ImageSource is not null;
        LabelText.Text = ShortName;
        LabelText.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        Icon.Source = ImageSource;
        Icon.Width = Icon.Height = ImageSize;
        Icon.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
        Icon.Margin = hasImage && hasText ? new Thickness(0, 0, 6, 0) : new Thickness(0);
    }

    private void UpdateToolTip() =>
        ToolTip = string.IsNullOrWhiteSpace(LongName) ? null : LongName;

    private void UpdateCorners()
    {
        const double radius = 4;
        ButtonCornerRadius = Position switch
        {
            SegmentPosition.Left => new CornerRadius(radius, 0, 0, radius),
            SegmentPosition.Right => new CornerRadius(0, radius, radius, 0),
            SegmentPosition.Middle => new CornerRadius(0),
            _ => new CornerRadius(radius)
        };
    }

    private bool _syncing;

    private void OnIsCheckedChanged(bool isChecked)
    {
        if (isChecked && !string.IsNullOrEmpty(GroupName) && !_syncing)
            UncheckSiblings();
        RaiseEvent(new RoutedEventArgs(CheckedChangedEvent, this));
    }

    private void UncheckSiblings()
    {
        var parent = Parent as Panel ?? VisualParent as Panel;
        if (parent is null) return;

        foreach (var child in parent.Children)
            if (child is BlenderToggleButton other && !ReferenceEquals(other, this) &&
                other.GroupName == GroupName && other.IsChecked)
            {
                other._syncing = true;
                try { other.IsChecked = false; }
                finally { other._syncing = false; }
            }
    }

    private void Toggle()
    {
        if (!string.IsNullOrEmpty(GroupName)) IsChecked = true;
        else IsChecked = !IsChecked;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        Toggle();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Space or Key.Enter)
        {
            Toggle();
            e.Handled = true;
        }
    }
}
