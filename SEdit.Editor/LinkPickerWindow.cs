using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SEdit.Core;

namespace SEdit.Editor;

/// <summary>Pick the links of a shape from a list, for links that are not in the preview (another branch).</summary>
public sealed class LinkPickerWindow : Window
{
    private readonly List<(BlenderControls.BlenderCheckBox Box, GraphEditor.LinkChoice Choice)> _items = new();

    public List<string> SelectedIds => _items.Where(item => item.Box.IsChecked).Select(item => item.Choice.Id).ToList();

    public LinkPickerWindow(string shapeId, IReadOnlyList<GraphEditor.LinkChoice> choices, ISet<string> selected)
    {
        Title = $"Links for {shapeId}";
        Width = 400;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x25, 0x25, 0x26));
        Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xEA));

        var text = new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xEA));
        var list = new StackPanel { Margin = new Thickness(12) };
        list.Children.Add(new TextBlock
        {
            Text = "Point-generated links appear under their point ID until the boundary is assigned.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = text,
            Margin = new Thickness(0, 0, 0, 8)
        });
        if (choices.Count == 0)
            list.Children.Add(new TextBlock { Text = "No links are created before this shape on its path.", TextWrapping = TextWrapping.Wrap, Foreground = text });
        foreach (var choice in choices)
        {
            string id = choice.IsPointLink ? $"{choice.Id} (point link)" : choice.Id;
            string label = $"{id}    {choice.Start} \u2192 {choice.End}" + (choice.Code.Length > 0 ? $"    [{choice.Code}]" : "");
            var box = new BlenderControls.BlenderCheckBox { ShortName = label, IsChecked = selected.Contains(choice.Id), Margin = new Thickness(0, 4, 0, 4) };
            _items.Add((box, choice));
            list.Children.Add(box);
        }

        var ok = new Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancel", IsCancel = true, Width = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }
}