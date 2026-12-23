using System.Windows;

namespace SEdit.Editor;

public partial class SettingsWindow : Window
{
    public double MinorGridSpacing => MinorGridSpacingBox.Value;
    public double MajorGridSpacing => MajorGridSpacingBox.Value;
    public double PreviewTextSize => PreviewTextSizeBox.Value;

    public SettingsWindow(double minorGridSpacing, double majorGridSpacing, double previewTextSize)
    {
        InitializeComponent();
        MinorGridSpacingBox.Value = minorGridSpacing;
        MajorGridSpacingBox.Value = majorGridSpacing;
        PreviewTextSizeBox.Value = previewTextSize;
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        if (!double.IsFinite(MinorGridSpacing) || MinorGridSpacing <= 0 ||
            !double.IsFinite(MajorGridSpacing) || MajorGridSpacing <= MinorGridSpacing ||
            !double.IsFinite(PreviewTextSize) || PreviewTextSize is < 8 or > 32)
        {
            MessageBox.Show(this, "Major spacing must be greater than minor spacing, both spacings must be positive finite numbers, and text size must be from 8 to 32.", "Settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
    }
}
