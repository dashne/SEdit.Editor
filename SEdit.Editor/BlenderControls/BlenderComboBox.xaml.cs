using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace BlenderControls;

/// <summary>Compact labelled selector with a Blender-style drop-down.</summary>
public partial class BlenderComboBox : UserControl
{
    public static readonly DependencyProperty ShortNameProperty = DependencyProperty.Register(
        nameof(ShortName), typeof(string), typeof(BlenderComboBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderComboBox)d).UpdateText()));

    public static readonly DependencyProperty LongNameProperty = DependencyProperty.Register(
        nameof(LongName), typeof(string), typeof(BlenderComboBox),
        new PropertyMetadata(string.Empty, (d, _) => ((BlenderComboBox)d).UpdateToolTip()));

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(BlenderComboBox),
        new PropertyMetadata(null, (d, e) => ((BlenderComboBox)d).OnItemsSourceChanged((IEnumerable?)e.NewValue)));

    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem), typeof(object), typeof(BlenderComboBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((BlenderComboBox)d).OnSelectedItemChanged(e.NewValue)));

    public static readonly DependencyProperty DisplayMemberPathProperty = DependencyProperty.Register(
        nameof(DisplayMemberPath), typeof(string), typeof(BlenderComboBox),
        new PropertyMetadata(string.Empty, (d, e) => ((BlenderComboBox)d).OnDisplayMemberPathChanged((string)e.NewValue)));

    public static readonly DependencyProperty IsDropDownOpenProperty = DependencyProperty.Register(
        nameof(IsDropDownOpen), typeof(bool), typeof(BlenderComboBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((BlenderComboBox)d).OnIsDropDownOpenChanged((bool)e.NewValue)));

    public string ShortName { get => (string)GetValue(ShortNameProperty); set => SetValue(ShortNameProperty, value); }
    public string LongName { get => (string)GetValue(LongNameProperty); set => SetValue(LongNameProperty, value); }
    public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
    public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
    public string DisplayMemberPath { get => (string)GetValue(DisplayMemberPathProperty); set => SetValue(DisplayMemberPathProperty, value); }
    public bool IsDropDownOpen { get => (bool)GetValue(IsDropDownOpenProperty); set => SetValue(IsDropDownOpenProperty, value); }

    private bool _syncing;
    private object? _itemOnOpen;
    private Window? _window;

    public BlenderComboBox()
    {
        InitializeComponent();
        List.SelectionChanged += List_SelectionChanged;
        List.PreviewMouseLeftButtonUp += List_PreviewMouseLeftButtonUp;
        DropPopup.Closed += DropPopup_Closed;
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null) _window.Deactivated += Window_Deactivated;
        };
        Unloaded += (_, _) =>
        {
            if (IsDropDownOpen) Close(restoreFocus: false);
            if (_window is not null) _window.Deactivated -= Window_Deactivated;
            _window = null;
        };
        UpdateText();
        UpdateToolTip();
    }

    private void OnItemsSourceChanged(IEnumerable? newValue)
    {
        _syncing = true;
        try
        {
            List.ItemsSource = newValue;
            List.SelectedItem = SelectedItem;
        }
        finally { _syncing = false; }
        UpdateText();
    }

    private void OnSelectedItemChanged(object? newValue)
    {
        if (!_syncing)
        {
            _syncing = true;
            try { List.SelectedItem = newValue; }
            finally { _syncing = false; }
        }
        UpdateText();
    }

    private void OnDisplayMemberPathChanged(string path)
    {
        List.DisplayMemberPath = path;
        UpdateText();
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        try { SetCurrentValue(SelectedItemProperty, List.SelectedItem); }
        finally { _syncing = false; }
        var binding = GetBindingExpression(SelectedItemProperty);
        if (binding?.ParentBinding.Mode is BindingMode.Default or BindingMode.TwoWay or BindingMode.OneWayToSource)
            binding.UpdateSource();
        UpdateText();
    }

    private void UpdateText()
    {
        if (LabelText is null) return;
        LabelText.Text = ShortName;
        LabelText.Visibility = string.IsNullOrEmpty(ShortName) ? Visibility.Collapsed : Visibility.Visible;
        ValueText.Text = GetDisplayText(SelectedItem);
    }

    private string GetDisplayText(object? item)
    {
        if (item is null) return string.Empty;
        if (string.IsNullOrEmpty(DisplayMemberPath)) return item.ToString() ?? string.Empty;
        var probe = new TextBlock();
        BindingOperations.SetBinding(probe, TextBlock.TextProperty, new Binding(DisplayMemberPath) { Source = item });
        return probe.Text;
    }

    private void UpdateToolTip() =>
        ToolTip = (IsDropDownOpen || string.IsNullOrWhiteSpace(LongName)) ? null : LongName;

    private void Chrome_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        IsDropDownOpen = !IsDropDownOpen;
        e.Handled = true;
    }

    private void OnIsDropDownOpenChanged(bool open)
    {
        if (open)
        {
            if (List.Items.Count == 0)
            {
                SetCurrentValue(IsDropDownOpenProperty, false);
                return;
            }
            _itemOnOpen = SelectedItem;
            PopupBorder.MinWidth = Chrome.ActualWidth;
            DropPopup.IsOpen = true;
            InputManager.Current.PreProcessInput += OnPreProcessInput;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!IsDropDownOpen) return;
                if (List.SelectedItem is { } selected)
                {
                    List.ScrollIntoView(selected);
                    List.UpdateLayout();
                    (List.ItemContainerGenerator.ContainerFromItem(selected) as ListBoxItem)?.Focus();
                }
                else
                {
                    List.Focus();
                }
            });
        }
        else
        {
            DropPopup.IsOpen = false;
            InputManager.Current.PreProcessInput -= OnPreProcessInput;
        }
        UpdateToolTip();
    }

    private void DropPopup_Closed(object? sender, EventArgs e)
    {
        if (IsDropDownOpen) SetCurrentValue(IsDropDownOpenProperty, false);
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is not MouseButtonEventArgs { ChangedButton: MouseButton.Left, ButtonState: MouseButtonState.Pressed } mouse)
            return;

        var source = mouse.OriginalSource as DependencyObject ?? mouse.Source as DependencyObject;
        if (IsWithin(source, this) || IsWithin(source, PopupBorder)) return;
        Close(restoreFocus: false);
    }

    private static bool IsWithin(DependencyObject? element, DependencyObject root)
    {
        while (element is not null)
        {
            if (ReferenceEquals(element, root)) return true;
            element = element switch
            {
                Visual or Visual3D => VisualTreeHelper.GetParent(element),
                FrameworkContentElement content => content.Parent,
                ContentElement content => ContentOperations.GetParent(content),
                _ => LogicalTreeHelper.GetParent(element)
            };
        }
        return false;
    }

    private void Close(bool restoreFocus = true)
    {
        IsDropDownOpen = false;
        if (restoreFocus) Focus();
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (IsDropDownOpen) Close(restoreFocus: false);
    }

    private void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        for (var element = e.OriginalSource as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is ListBoxItem item)
            {
                List.SelectedItem = List.ItemContainerGenerator.ItemFromContainer(item);
                Close();
                e.Handled = true;
                return;
            }
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (IsDropDownOpen)
        {
            if (e.Key == Key.Escape)
            {
                SelectedItem = _itemOnOpen;
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                Close();
                e.Handled = true;
            }
        }
        else if (e.Key is Key.Enter or Key.Space or Key.F4)
        {
            IsDropDownOpen = true;
            e.Handled = true;
        }
    }
}
