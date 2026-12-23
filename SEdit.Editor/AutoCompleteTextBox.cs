using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SEdit.Core;

namespace SEdit.Editor;

public delegate IReadOnlyList<Suggestion> SuggestProvider(string text, int caret, bool force);

/// <summary>TextBox with a suggestion popup. Tab or Enter accepts, Esc closes, Ctrl+Space opens.</summary>
public sealed class AutoCompleteTextBox : TextBox
{
    public static readonly DependencyProperty ProviderProperty =
        DependencyProperty.Register(nameof(Provider), typeof(SuggestProvider), typeof(AutoCompleteTextBox));

    public SuggestProvider? Provider
    {
        get => (SuggestProvider?)GetValue(ProviderProperty);
        set => SetValue(ProviderProperty, value);
    }

    private readonly Popup _popup;
    private readonly ListBox _list;
    private bool _accepting;

    public AutoCompleteTextBox()
    {
        _list = new ListBox { Focusable = false, MaxHeight = 200, MinWidth = 160, DisplayMemberPath = nameof(Suggestion.Label) };
        _list.MouseLeftButtonUp += (_, _) => Accept();
        _popup = new Popup
        {
            Child = new Border { BorderThickness = new Thickness(1), BorderBrush = System.Windows.Media.Brushes.Gray, Child = _list },
            PlacementTarget = this,
            Placement = PlacementMode.Bottom,
            StaysOpen = false
        };

        TextChanged += (_, _) => { if (!_accepting && IsKeyboardFocused) Refresh(false); };
        LostKeyboardFocus += (_, _) => { if (!_list.IsMouseOver) _popup.IsOpen = false; };
    }

    private void Refresh(bool force)
    {
        var items = Provider?.Invoke(Text, CaretIndex, force);
        if (items == null || items.Count == 0) { _popup.IsOpen = false; return; }

        _list.ItemsSource = items;
        _list.SelectedIndex = 0;
        _popup.IsOpen = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Refresh(true);
            e.Handled = true;
        }
        else if (_popup.IsOpen)
        {
            switch (e.Key)
            {
                case Key.Down: _list.SelectedIndex = Math.Min(_list.SelectedIndex + 1, _list.Items.Count - 1); e.Handled = true; break;
                case Key.Up: _list.SelectedIndex = Math.Max(_list.SelectedIndex - 1, 0); e.Handled = true; break;
                case Key.Tab:
                case Key.Enter: Accept(); e.Handled = true; break;
                case Key.Escape: _popup.IsOpen = false; e.Handled = true; break;
            }
        }
        base.OnPreviewKeyDown(e);
    }

    private void Accept()
    {
        if (_list.SelectedItem is not Suggestion s) return;

        _accepting = true;
        Text = Text.Remove(s.ReplaceStart, s.ReplaceLength).Insert(s.ReplaceStart, s.Insert);
        CaretIndex = s.ReplaceStart + s.Insert.Length;
        _accepting = false;

        _popup.IsOpen = false;
        Focus();
        Refresh(false); // "P1." continues into members
    }
}
