# Run from the repo root. Gives every node type its own UserControl.
$ErrorActionPreference = 'Stop'
$editor = Join-Path (Get-Location).Path 'SEdit.Editor'
$views  = Join-Path (Join-Path $editor 'Nodes') 'nodeViews'
$vms    = Join-Path (Join-Path $editor 'Nodes') 'nodeVms'

function Read($p) { [IO.File]::ReadAllText($p) }
function Save($p, $t) {
    $bom = $true
    if (Test-Path $p) { $b = [IO.File]::ReadAllBytes($p); $bom = $b.Length -ge 3 -and $b[0] -eq 0xEF -and $b[1] -eq 0xBB -and $b[2] -eq 0xBF }
    [IO.File]::WriteAllText($p, $t, (New-Object Text.UTF8Encoding($bom)))
}
function Edit($text, $pattern, $replacement, $what) {
    $r = [regex]$pattern
    if (-not $r.IsMatch($text)) { throw "Not found: $what. Nothing was changed." }
    $r.Replace($text, $replacement, 1)
}

$mainPath = Join-Path $editor 'MainWindow.xaml'
$appPath  = Join-Path $editor 'App.xaml'
$vmPath   = Join-Path $vms 'NodeVm.cs'
$facPath  = Join-Path $vms 'NodeVmFactory.cs'
$main = Read $mainPath; $app = Read $appPath; $vm = Read $vmPath; $fac = Read $facPath

# MainWindow: drop the old per-node templates, pick the view by node type
$main = [regex]::Replace($main, '(?s)[ \t]*<ResourceDictionary\.MergedDictionaries>\s*(<!--\s*)?<ResourceDictionary Source="Nodes/nodeViews/.*?</ResourceDictionary\.MergedDictionaries>[ \t]*\r?\n', '')
$main = [regex]::Replace($main, '[ \t]*<DataTemplate DataType="\{x:Type nodeVms:\w+\}">\s*<views:\w+\s*/>\s*</DataTemplate>[ \t]*\r?\n', '')
if ($main -notmatch 'x:Key="NodeViewSelector"') {
    $main = Edit $main '([ \t]*)<BooleanToVisibilityConverter x:Key="BoolToVisibility"\s*/>' "`$0`r`n`$1<views:NodeViewSelector x:Key=`"NodeViewSelector`" />" 'BoolToVisibility in MainWindow.xaml'
    $main = Edit $main '<ContentControl Content="\{Binding\}"\s*/>' '<ContentControl Content="{Binding}" ContentTemplateSelector="{StaticResource NodeViewSelector}" />' 'node ContentControl in MainWindow.xaml'
}

# App.xaml: shared style for node items
if ($app -notmatch 'x:Key="NodeExtras"') {
    $style = @'

            <Style x:Key="NodeExtras" TargetType="StackPanel">
                <Setter Property="Width" Value="190" />
                <Setter Property="Margin" Value="10,0" />
                <Style.Triggers>
                    <DataTrigger Binding="{Binding IsExpanded}" Value="False">
                        <Setter Property="Visibility" Value="Collapsed" />
                    </DataTrigger>
                </Style.Triggers>
            </Style>
'@
    $app = Edit $app '</ResourceDictionary\.MergedDictionaries>' ('$0' + $style) 'MergedDictionaries in App.xaml'
}

# NodeVm and factory: remember the node type
if ($vm -notmatch '\bNodeType\b') {
    $vm = Edit $vm '(public class NodeVm : Observable\s*\{)' "`$1`r`n    public string NodeType { get; set; } = `"`";" 'class NodeVm'
}
if ($fac -notmatch '\bNodeType\b') {
    $fac = Edit $fac '([ \t]*)vm\.Id = node\.Id;' "`$1vm.NodeType = node.GetType().Name;`r`n`$0" 'vm.Id in NodeVmFactory.cs'
}

Save $mainPath $main; Save $appPath $app; Save $vmPath $vm; Save $facPath $fac

Save (Join-Path $views 'NodeViewSelector.cs') @'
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
'@

$nodes = 'Point','AuxiliaryPoint','AuxiliaryMarkPoint','AuxiliaryIntersection','IntersectionPoint','GetMarkPoint',
         'Link','SurfaceLink','Curve','DaylightRounding','FilletArc','OffsetGeometry','LoopGeometry',
         'AuxiliaryLink','AuxiliaryCurve','AuxiliarySurfaceLink','LayoutMode','Baseline','SE','Cant',
         'Set','Branch','Loop','Call','Shape','Output','Property','Math','Logic','Group'

foreach ($node in $nodes) {
    $name = "${node}NodeView"
    $xaml = Join-Path $views "$name.xaml"
    if ((Test-Path $xaml) -and (Read $xaml) -match '<UserControl') { Write-Host "kept    $name"; continue }
    Save $xaml @"
<UserControl x:Class="SEdit.Editor.Nodes.nodeViews.$name"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:views="clr-namespace:SEdit.Editor.Nodes.nodeViews">
    <StackPanel>
        <views:NodeContentView />
        <StackPanel Style="{StaticResource NodeExtras}">
            <!-- add items here -->
        </StackPanel>
    </StackPanel>
</UserControl>
"@
    Save "$xaml.cs" @"
using System.Windows.Controls;

namespace SEdit.Editor.Nodes.nodeViews;

public partial class $name : UserControl
{
    public $name()
    {
        InitializeComponent();
    }
}
"@
    Write-Host "created $name"
}
Write-Host 'Done.'
