using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NovaStream.Desktop;

internal sealed class EditorDialog : Window
{
    private readonly StackPanel fields = new();
    private readonly Button submit;

    private EditorDialog(Window owner, string title, string action)
    {
        Owner = owner;
        Title = title;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        Width = 440;
        Style = (Style)Application.Current.FindResource(typeof(Window));

        var layout = new StackPanel { Margin = new Thickness(24, 20, 24, 23) };
        layout.Children.Add(new TextBlock { Text = title, FontSize = 25, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 13) });
        layout.Children.Add(fields);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 17, 0, 0) };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 7, 0) });
        submit = new Button { Content = action, IsDefault = true, MinWidth = 80, Style = (Style)FindResource("Primary") };
        submit.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(submit);
        layout.Children.Add(buttons);
        Content = layout;
        Loaded += (_, _) => MainWindow.ApplyCaption(this, DesktopSettings.Load().IsLight);
    }

    internal static string[]? Ask(Window owner, string title, string action, params (string Label, string Value, int Limit)[] prompts)
    {
        var dialog = new EditorDialog(owner, title, action);
        var inputs = new List<TextBox>();
        foreach (var prompt in prompts)
        {
            var input = new TextBox
            {
                Text = prompt.Value, MaxLength = prompt.Limit, Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = prompt.Label == "Description" ? TextWrapping.Wrap : TextWrapping.NoWrap
            };
            var label = new Label { Content = prompt.Label, Target = input, Padding = new Thickness(0, 0, 0, 4) };
            label.SetResourceReference(ForegroundProperty, "TextBrush");
            System.Windows.Automation.AutomationProperties.SetName(input, prompt.Label);
            dialog.fields.Children.Add(label);
            dialog.fields.Children.Add(input);
            inputs.Add(input);
        }
        void UpdateSubmit() => dialog.submit.IsEnabled = !string.IsNullOrWhiteSpace(inputs[0].Text);
        inputs[0].TextChanged += (_, _) => UpdateSubmit();
        UpdateSubmit();
        dialog.Loaded += (_, _) => { inputs[0].Focus(); inputs[0].SelectAll(); };
        return dialog.ShowDialog() == true ? inputs.Select(input => input.Text.Trim()).ToArray() : null;
    }

    internal static Playlist? PickPlaylist(Window owner, Playlist[] playlists)
    {
        var dialog = new EditorDialog(owner, "Add to playlist", "Continue");
        var choices = playlists.Append(new Playlist { Name = "＋  Create a playlist" }).ToArray();
        var list = new ListBox
        {
            ItemsSource = choices, DisplayMemberPath = nameof(Playlist.Name), SelectedIndex = 0,
            MaxHeight = 280, Style = (Style)dialog.FindResource("TrackList")
        };
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is not null) dialog.DialogResult = true; };
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && list.SelectedItem is not null)
            {
                e.Handled = true;
                dialog.DialogResult = true;
            }
        };
        dialog.fields.Children.Add(list);
        dialog.Loaded += (_, _) => list.Focus();
        return dialog.ShowDialog() == true ? list.SelectedItem as Playlist : null;
    }
}
