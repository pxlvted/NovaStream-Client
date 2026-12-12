using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaStream.Desktop;

public partial class MainWindow
{
    private readonly Slider[] equalizerSliders = new Slider[EqualizerSettings.Frequencies.Length];
    private readonly DispatcherTimer equalizerSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool updatingEqualizer;

    private void InitializeEqualizer()
    {
        updatingEqualizer = true;
        foreach (var (frequency, index) in EqualizerSettings.Frequencies.Select((frequency, index) => (frequency, index)))
        {
            EqualizerBands.ColumnDefinitions.Add(new ColumnDefinition());
            var band = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var slider = new Slider
            {
                Style = (Style)FindResource("EqualizerBandSlider"), Orientation = Orientation.Vertical,
                Height = 142, Minimum = -12, Maximum = 12, TickFrequency = .5,
                IsMoveToPointEnabled = true, HorizontalAlignment = HorizontalAlignment.Center
            };
            AutomationProperties.SetName(slider, $"{frequency:g} hertz equaliser gain");
            equalizerSliders[index] = slider;
            var frequencyLabel = new TextBlock
            {
                Text = frequency >= 1000 ? $"{frequency / 1000:g}k" : $"{frequency:g}",
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)FindResource("MutedBrush"), FontSize = 10, Margin = new Thickness(0, 3, 0, 0)
            };
            var value = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 10 };
            slider.Tag = value;
            slider.ValueChanged += EqualizerBandChanged;
            band.Children.Add(slider);
            band.Children.Add(frequencyLabel);
            band.Children.Add(value);
            Grid.SetColumn(band, index);
            EqualizerBands.Children.Add(band);
        }
        EqualizerEnabled.IsChecked = settings.Equalizer.Enabled;
        UpdateEqualizerPresets(settings.Equalizer.SelectedPreset);
        SetEqualizerSliders(settings.Equalizer.Gains);
        SetEqualizerPreamp(settings.Equalizer.PreampDb);
        updatingEqualizer = false;
        equalizerSaveTimer.Tick += (_, _) => { equalizerSaveTimer.Stop(); SaveSettings(); };
    }

    private void UpdateEqualizerPresets(string selected)
    {
        var names = new[] { "Custom" }.Concat(EqualizerSettings.BuiltInPresets.Select(p => p.Name))
            .Concat(settings.Equalizer.CustomPresets.Select(p => p.Name)).ToArray();
        if (!names.Contains(selected)) selected = "Custom";
        EqualizerPresetLabel.Text = selected;
        EqualizerPresetItems.Children.Clear();
        foreach (var name in names)
        {
            var button = new Button
            {
                Content = name, Tag = name, Style = (Style)FindResource("Nav"),
                HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1, 0, 1)
            };
            button.SetResourceReference(Control.BackgroundProperty, name == selected ? "SelectionBrush" : "InputBrush");
            AutomationProperties.SetName(button, $"Select {name} equaliser preset");
            button.Click += EqualizerPresetClicked;
            EqualizerPresetItems.Children.Add(button);
        }
        DeleteEqualizerPreset.IsEnabled = settings.Equalizer.CustomPresets.Any(p => p.Name == selected);
    }

    private void SetEqualizerSliders(double[] gains)
    {
        for (var i = 0; i < equalizerSliders.Length; i++)
        {
            equalizerSliders[i].Value = gains[i];
            ((TextBlock)equalizerSliders[i].Tag).Text = $"{gains[i]:+0.#;-0.#;0} dB";
        }
        EqualizerResponse.Update(gains);
    }

    private void SetEqualizerPreamp(double value)
    {
        EqualizerPreamp.Value = value;
        EqualizerPreampValue.Text = $"{value:+0.#;-0.#;0} dB";
    }

    private void ApplyEqualizerSettings(EqualizerSettings next)
    {
        settings = settings with { Equalizer = next.Normalize() };
        audio?.SetEqualizer(settings.Equalizer);
        equalizerSaveTimer.Stop();
        equalizerSaveTimer.Start();
    }

    private void EqualizerClicked(object sender, RoutedEventArgs e)
    {
        EqualizerOverlay.Visibility = EqualizerOverlay.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (EqualizerOverlay.Visibility != Visibility.Visible)
            EqualizerPresetMenu.Visibility = Visibility.Collapsed;
        SetNavSelection(EqualizerButton, EqualizerOverlay.Visibility == Visibility.Visible);
    }

    private void EqualizerEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (!updatingEqualizer && settings is not null)
            ApplyEqualizerSettings(settings.Equalizer with { Enabled = EqualizerEnabled.IsChecked == true });
    }

    private void EqualizerPresetMenuClicked(object sender, RoutedEventArgs e)
    {
        if (EqualizerPresetMenu.Visibility == Visibility.Visible)
            EqualizerPresetMenu.Visibility = Visibility.Collapsed;
        else
        {
            UpdateEqualizerPresets(settings.Equalizer.SelectedPreset);
            EqualizerPresetMenu.Visibility = Visibility.Visible;
        }
    }

    private void EqualizerPresetClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name }) return;
        EqualizerPresetMenu.Visibility = Visibility.Collapsed;
        var preset = EqualizerSettings.BuiltInPresets.Concat(settings.Equalizer.CustomPresets).FirstOrDefault(p => p.Name == name);
        if (preset is null)
        {
            ApplyEqualizerSettings(settings.Equalizer with { SelectedPreset = "Custom" });
            UpdateEqualizerPresets("Custom");
            return;
        }
        updatingEqualizer = true;
        SetEqualizerSliders(preset.Gains);
        SetEqualizerPreamp(preset.PreampDb);
        updatingEqualizer = false;
        ApplyEqualizerSettings(settings.Equalizer with { Gains = preset.Gains.ToArray(), PreampDb = preset.PreampDb, SelectedPreset = name });
        UpdateEqualizerPresets(name);
        EqualizerPresetName.Text = name;
    }

    private void EqualizerBandChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is not Slider slider || slider.Tag is not TextBlock label) return;
        label.Text = $"{e.NewValue:+0.#;-0.#;0} dB";
        if (updatingEqualizer) return;
        var gains = equalizerSliders.Select(s => s.Value).ToArray();
        EqualizerPresetLabel.Text = "Custom";
        DeleteEqualizerPreset.IsEnabled = false;
        EqualizerResponse.Update(gains);
        ApplyEqualizerSettings(settings.Equalizer with { Gains = gains, SelectedPreset = "Custom" });
    }

    private void EqualizerPreampChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        EqualizerPreampValue.Text = $"{e.NewValue:+0.#;-0.#;0} dB";
        if (updatingEqualizer) return;
        EqualizerPresetLabel.Text = "Custom";
        DeleteEqualizerPreset.IsEnabled = false;
        ApplyEqualizerSettings(settings.Equalizer with { PreampDb = e.NewValue, SelectedPreset = "Custom" });
    }

    private void SaveEqualizerPresetClicked(object sender, RoutedEventArgs e)
    {
        var name = EqualizerPresetName.Text.Trim();
        if (name.Length == 0 || name.Equals("Custom", StringComparison.OrdinalIgnoreCase) ||
            EqualizerSettings.BuiltInPresets.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            ShowStatus("Enter a name that is different from the built-in presets.", error: true);
            EqualizerPresetName.Focus();
            return;
        }
        var presets = settings.Equalizer.CustomPresets.Where(p => !p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (presets.Count >= 30)
        {
            ShowStatus("You can save up to 30 equaliser presets.", error: true);
            return;
        }
        presets.Add(new EqualizerPreset(name, equalizerSliders.Select(s => s.Value).ToArray()) { PreampDb = EqualizerPreamp.Value });
        updatingEqualizer = true;
        ApplyEqualizerSettings(settings.Equalizer with { CustomPresets = presets.ToArray(), SelectedPreset = name });
        UpdateEqualizerPresets(name);
        updatingEqualizer = false;
        SaveSettings();
        ShowStatus($"Saved equaliser preset “{name}”.");
    }

    private void DeleteEqualizerPresetClicked(object sender, RoutedEventArgs e)
    {
        var name = settings.Equalizer.SelectedPreset;
        if (!settings.Equalizer.CustomPresets.Any(p => p.Name == name)) return;
        updatingEqualizer = true;
        ApplyEqualizerSettings(settings.Equalizer with
        {
            CustomPresets = settings.Equalizer.CustomPresets.Where(p => p.Name != name).ToArray(),
            SelectedPreset = "Custom"
        });
        UpdateEqualizerPresets("Custom");
        EqualizerPresetName.Clear();
        updatingEqualizer = false;
        SaveSettings();
    }
}
