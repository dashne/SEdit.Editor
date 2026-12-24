# Run from the repo root.  node-demo.ps1 adds the demo;  node-demo.ps1 -Remove takes it out.
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
$editor = Join-Path (Get-Location).Path 'SEdit.Editor'
$dir = Join-Path $editor 'Mvvm'
$appPath = Join-Path $editor 'App.xaml'
if (-not (Test-Path $appPath)) { throw 'Run this from the folder that contains SEdit.Editor.' }

function SetStartup($from, $to) {
    $app = [IO.File]::ReadAllText($appPath)
    [IO.File]::WriteAllText($appPath, $app.Replace("StartupUri=`"$from`"", "StartupUri=`"$to`""))
}

if ($Remove) {
    SetStartup 'Mvvm/DemoWindow.xaml' 'MainWindow.xaml'
    if (Test-Path $dir) { Remove-Item $dir -Recurse }
    Write-Host 'Demo removed.'
    return
}

# Running it again rewrites the demo files.
if (Test-Path $dir) { Remove-Item $dir -Recurse }
New-Item -ItemType Directory $dir | Out-Null

function Add($name, $text) { [IO.File]::WriteAllText((Join-Path $dir $name), $text) }

function AddView($name, $body) {
    Add "$name.xaml" @"
<UserControl x:Class="SEdit.Editor.Mvvm.$name"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
$body
</UserControl>
"@
    Add "$name.xaml.cs" @"
namespace SEdit.Editor.Mvvm;

public partial class $name : System.Windows.Controls.UserControl
{
    public $name() => InitializeComponent();
}
"@
}

Add 'PointNodeDemo.cs' @'
using System.Collections.ObjectModel;

namespace SEdit.Editor.Mvvm;

public record PointRef(string Name);

public abstract class NodePartVm : Observable { }

public sealed class NodeVm : Observable
{
    public string Title { get; set; } = "";
    public ObservableCollection<NodePartVm> Parts { get; } = new();
}

public sealed class FromPartVm : NodePartVm
{
    private PointRef? _from;
    public PointRef? From { get => _from; set => Set(ref _from, value); }
    public ObservableCollection<PointRef> Options { get; } = new();
}

public sealed class OffsetPartVm : NodePartVm
{
    private double _dx, _dy;
    public double Dx { get => _dx; set => Set(ref _dx, value); }
    public double Dy { get => _dy; set => Set(ref _dy, value); }
}

public sealed class CodePartVm : NodePartVm
{
    private string _code = "";
    public string Code { get => _code; set => Set(ref _code, value); }
}

public sealed class AddLinkPartVm : NodePartVm
{
    private bool _addLink;
    public bool AddLink { get => _addLink; set => Set(ref _addLink, value); }
}

public static class NodeFactory
{
    public static NodeVm Point(string title, IEnumerable<PointRef> earlierPoints)
    {
        var from = new FromPartVm();
        foreach (var point in earlierPoints) from.Options.Add(point);

        var node = new NodeVm { Title = title };
        node.Parts.Add(from);
        node.Parts.Add(new OffsetPartVm());
        node.Parts.Add(new CodePartVm());
        return node;
    }

    public static NodeVm AuxiliaryPoint(string title, IEnumerable<PointRef> earlierPoints)
    {
        var from = new FromPartVm();
        foreach (var point in earlierPoints) from.Options.Add(point);

        var node = new NodeVm { Title = title };
        node.Parts.Add(from);
        node.Parts.Add(new OffsetPartVm());
        node.Parts.Add(new AddLinkPartVm());
        return node;
    }
}
'@

AddView 'NodeView' @'
    <Border Background="#292A31" CornerRadius="6" Width="220">
        <StackPanel Margin="8">
            <TextBlock Text="{Binding Title}" Foreground="White" FontSize="18" />
            <ItemsControl ItemsSource="{Binding Parts}" />
        </StackPanel>
    </Border>
'@

AddView 'FromView' @'
    <DockPanel Margin="0,4">
        <TextBlock Text="From" Width="50" Foreground="White" />
        <ComboBox ItemsSource="{Binding Options}" SelectedItem="{Binding From}" DisplayMemberPath="Name" />
    </DockPanel>
'@

AddView 'OffsetView' @'
    <StackPanel>
        <DockPanel Margin="0,4">
            <TextBlock Text="Dx" Width="50" Foreground="White" />
            <TextBox Text="{Binding Dx}" />
        </DockPanel>
        <DockPanel Margin="0,4">
            <TextBlock Text="Dy" Width="50" Foreground="White" />
            <TextBox Text="{Binding Dy}" />
        </DockPanel>
    </StackPanel>
'@

AddView 'CodeView' @'
    <DockPanel Margin="0,4">
        <TextBlock Text="Code" Width="50" Foreground="White" />
        <TextBox Text="{Binding Code}" />
    </DockPanel>
'@

AddView 'AddLinkView' @'
    <CheckBox Content="Add link" IsChecked="{Binding AddLink}" Foreground="White" Margin="0,4" />
'@

Add 'DemoWindow.xaml' @'
<Window x:Class="SEdit.Editor.Mvvm.DemoWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:m="clr-namespace:SEdit.Editor.Mvvm"
        Title="Node demo" Width="540" Height="300" Background="#1E1F24">
    <Window.Resources>
        <DataTemplate DataType="{x:Type m:NodeVm}"><m:NodeView /></DataTemplate>
        <DataTemplate DataType="{x:Type m:FromPartVm}"><m:FromView /></DataTemplate>
        <DataTemplate DataType="{x:Type m:OffsetPartVm}"><m:OffsetView /></DataTemplate>
        <DataTemplate DataType="{x:Type m:CodePartVm}"><m:CodeView /></DataTemplate>
        <DataTemplate DataType="{x:Type m:AddLinkPartVm}"><m:AddLinkView /></DataTemplate>
    </Window.Resources>
    <ItemsControl ItemsSource="{Binding}" Margin="20">
        <ItemsControl.ItemsPanel>
            <ItemsPanelTemplate><StackPanel Orientation="Horizontal" /></ItemsPanelTemplate>
        </ItemsControl.ItemsPanel>
        <ItemsControl.ItemContainerStyle>
            <Style TargetType="ContentPresenter">
                <Setter Property="Margin" Value="0,0,20,0" />
            </Style>
        </ItemsControl.ItemContainerStyle>
    </ItemsControl>
</Window>
'@

Add 'DemoWindow.xaml.cs' @'
namespace SEdit.Editor.Mvvm;

public partial class DemoWindow : System.Windows.Window
{
    public DemoWindow()
    {
        InitializeComponent();
        PointRef[] earlier = [new("P1")];
        DataContext = new[] { NodeFactory.Point("P2", earlier), NodeFactory.AuxiliaryPoint("AP1", earlier) };
    }
}
'@

SetStartup 'MainWindow.xaml' 'Mvvm/DemoWindow.xaml'
Write-Host 'Demo added. Press F5.'
