using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BlenderControls;

/// <summary>Blender-style workspace tab strip with an optional add button.</summary>
public partial class BlenderTabControl : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(BlenderTabControl),
        new PropertyMetadata(null, (d, e) => ((BlenderTabControl)d).OnItemsSourceChanged((IEnumerable?)e.NewValue)));

    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem), typeof(object), typeof(BlenderTabControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((BlenderTabControl)d).OnSelectedItemChanged(e.NewValue)));

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(BlenderTabControl),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((BlenderTabControl)d).OnSelectedIndexChanged((int)e.NewValue)));

    public static readonly DependencyProperty DisplayMemberPathProperty = DependencyProperty.Register(
        nameof(DisplayMemberPath), typeof(string), typeof(BlenderTabControl),
        new PropertyMetadata(string.Empty, (d, e) => ((BlenderTabControl)d).Tabs.DisplayMemberPath = (string)e.NewValue));

    public static readonly DependencyProperty ShowAddButtonProperty = DependencyProperty.Register(
        nameof(ShowAddButton), typeof(bool), typeof(BlenderTabControl), new PropertyMetadata(false));

    public static readonly DependencyProperty AddToolTipProperty = DependencyProperty.Register(
        nameof(AddToolTip), typeof(string), typeof(BlenderTabControl), new PropertyMetadata("Add"));

    public static readonly RoutedEvent SelectionChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(SelectionChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(BlenderTabControl));

    public static readonly RoutedEvent AddRequestedEvent = EventManager.RegisterRoutedEvent(
        nameof(AddRequested), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(BlenderTabControl));

    public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
    public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
    public string DisplayMemberPath { get => (string)GetValue(DisplayMemberPathProperty); set => SetValue(DisplayMemberPathProperty, value); }
    public bool ShowAddButton { get => (bool)GetValue(ShowAddButtonProperty); set => SetValue(ShowAddButtonProperty, value); }
    public string AddToolTip { get => (string)GetValue(AddToolTipProperty); set => SetValue(AddToolTipProperty, value); }

    public event RoutedEventHandler SelectionChanged
    {
        add => AddHandler(SelectionChangedEvent, value);
        remove => RemoveHandler(SelectionChangedEvent, value);
    }

    public event RoutedEventHandler AddRequested
    {
        add => AddHandler(AddRequestedEvent, value);
        remove => RemoveHandler(AddRequestedEvent, value);
    }

    private bool _syncing;

    public BlenderTabControl()
    {
        InitializeComponent();
        Tabs.SelectionChanged += Tabs_SelectionChanged;
    }

    private void OnItemsSourceChanged(IEnumerable? newValue)
    {
        _syncing = true;
        try
        {
            Tabs.ItemsSource = newValue;
            if (SelectedItem is not null) Tabs.SelectedItem = SelectedItem;
            else if (SelectedIndex >= 0 && SelectedIndex < Tabs.Items.Count) Tabs.SelectedIndex = SelectedIndex;
        }
        finally { _syncing = false; }

        if (Tabs.SelectedIndex < 0 && Tabs.Items.Count > 0)
            Tabs.SelectedIndex = 0;
    }

    private void OnSelectedItemChanged(object? item)
    {
        if (_syncing) return;
        _syncing = true;
        try { Tabs.SelectedItem = item; }
        finally { _syncing = false; }
    }

    private void OnSelectedIndexChanged(int index)
    {
        if (_syncing) return;
        _syncing = true;
        try { Tabs.SelectedIndex = index; }
        finally { _syncing = false; }
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            SelectedItem = Tabs.SelectedItem;
            SelectedIndex = Tabs.SelectedIndex;
        }
        finally { _syncing = false; }

        RaiseEvent(new RoutedEventArgs(SelectionChangedEvent, this));
    }

    private void AddButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        RaiseEvent(new RoutedEventArgs(AddRequestedEvent, this));
        e.Handled = true;
    }
}
