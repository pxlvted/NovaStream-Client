using System.Windows;
using System.Windows.Controls;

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
}
