using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ScriptDeepView.Desktop.Views;

/// <summary>Fenêtre de confirmation oui/non (texte brut, jamais interprété).</summary>
public sealed class ConfirmDialog : Window
{
    public ConfirmDialog()
        : this(string.Empty, string.Empty, "OK", "Cancel")
    {
    }

    public ConfirmDialog(string title, string message, string yes, string no)
    {
        Title = title;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var yesButton = new Button { Content = yes, IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var noButton = new Button { Content = no, IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        yesButton.Click += (_, _) => Close(true);
        noButton.Click += (_, _) => Close(false);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new SelectableTextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { noButton, yesButton },
                },
            },
        };
    }
}
