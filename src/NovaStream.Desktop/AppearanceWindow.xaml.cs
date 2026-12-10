using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace NovaStream.Desktop;

public partial class AppearanceWindow : Window
{
    internal DesktopSettings Settings { get; private set; }

    internal AppearanceWindow(DesktopSettings settings)
    {
        Settings = settings;
        InitializeComponent();
        SetControls(settings);
    }

    private void SetControls(DesktopSettings settings)
    {
        ((RadioButton)Themes.Children[(int)settings.Theme]).IsChecked = true;
        AccentInput.Text = settings.Accent;
        PageZoom.Value = settings.Zoom;
        SidebarWidth.Value = settings.SidebarWidth;
        Comfortable.IsChecked = settings.Density == Density.Comfortable;
        Compact.IsChecked = !Comfortable.IsChecked;
        ReduceMotion.IsChecked = settings.ReduceMotion;
        Validation.Visibility = Visibility.Collapsed;
    }

    private void AccentClicked(object sender, RoutedEventArgs e)
    {
        AccentInput.Text = (string)((Button)sender).Tag;
        Validation.Visibility = Visibility.Collapsed;
    }

    private void ResetClicked(object sender, RoutedEventArgs e) => SetControls(new DesktopSettings());

    private void ApplyClicked(object sender, RoutedEventArgs e)
    {
        var accent = AccentInput.Text.Trim();
        if (accent.Length > 0 && !DesktopSettings.IsAccent(accent))
        {
            Validation.Text = "Enter a six-digit hex color such as #F13A4C, or select Website.";
            Validation.Visibility = Visibility.Visible;
            AccentInput.Focus();
            return;
        }

        var theme = Themes.Children.OfType<RadioButton>().First(button => button.IsChecked == true);
        Settings = Settings with
        {
            Accent = accent.ToUpperInvariant(),
            Theme = (ColorTheme)Themes.Children.IndexOf(theme),
            Density = Compact.IsChecked == true ? Density.Compact : Density.Comfortable,
            Zoom = (int)PageZoom.Value,
            SidebarWidth = (int)SidebarWidth.Value,
            ReduceMotion = ReduceMotion.IsChecked == true
        };
        DialogResult = true;
    }
}
