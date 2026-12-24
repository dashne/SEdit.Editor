using System.Windows;
using System.Windows.Controls;
using SEdit.Editor.Nodes.nodeVms;

namespace SEdit.Editor.Nodes.nodeViews;

/// <summary>Shows a node with the UserControl named after its type: PointNode uses PointNodeView.</summary>
public sealed class NodeViewSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not NodeVm node) return null;
        var view = Type.GetType($"SEdit.Editor.Nodes.nodeViews.{node.NodeType}View") ?? typeof(NodeContentView);
        return new DataTemplate { VisualTree = new FrameworkElementFactory(view) };
    }
}