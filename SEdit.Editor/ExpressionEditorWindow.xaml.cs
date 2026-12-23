using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SEdit.Core;

namespace SEdit.Editor;

public partial class ExpressionEditorWindow : Window
{
    private readonly bool _isExpression;

    public string ExpressionText => Editor.Text;

    public ExpressionEditorWindow(string fieldName, string value, bool isExpression)
    {
        InitializeComponent();
        _isExpression = isExpression;
        Title = $"Expression Editor - {fieldName}";
        Editor.Text = value;
        Editor.CaretIndex = Editor.Text.Length;
        UpdatePreview();
    }

    private void OnExpressionChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

    private void OnInsertToken(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string token }) return;
        int start = Editor.SelectionStart;
        Editor.SelectedText = token;
        Editor.CaretIndex = start + token.Length;
        Editor.Focus();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;

    private void UpdatePreview()
    {
        string text = Editor.Text;
        if (!_isExpression)
        {
            PreviewText.Text = text.Length == 0 ? "(empty text value)" : text;
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            PreviewText.Text = "Enter an expression.";
            PreviewText.Foreground = System.Windows.Media.Brushes.Salmon;
            return;
        }

        try
        {
            Func<Lookup, double> expression = SEdit.Core.Expression.Compile(text);
            try
            {
                double result = expression(_ => throw new KeyNotFoundException());
                PreviewText.Text = result.ToString("G", CultureInfo.InvariantCulture);
                PreviewText.Foreground = System.Windows.Media.Brushes.LightGreen;
            }
            catch (KeyNotFoundException)
            {
                PreviewText.Text = "Valid expression\nUses variable(s).";
                PreviewText.Foreground = System.Windows.Media.Brushes.LightGreen;
            }
        }
        catch (FormatException ex)
        {
            PreviewText.Text = ex.Message;
            PreviewText.Foreground = System.Windows.Media.Brushes.Salmon;
        }
    }
}
