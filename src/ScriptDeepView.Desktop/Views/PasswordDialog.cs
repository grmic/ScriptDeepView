using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ScriptDeepView.Desktop.Localization;

namespace ScriptDeepView.Desktop.Views;

/// <summary>Saisie d'un mot de passe ; renvoie <c>null</c> si l'utilisateur annule.</summary>
public sealed class PasswordDialog : Window
{
    public PasswordDialog()
        : this(string.Empty, string.Empty, null)
    {
    }

    public PasswordDialog(string title, string message, string? error)
    {
        Title = title;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var password = new TextBox { PasswordChar = '•' };
        var ok = new Button { Content = Loc.Get("Dialog.Ok"), IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Loc.Get("Common.Cancel"), IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) => Close(password.Text ?? string.Empty);
        cancel.Click += (_, _) => Close(null);
        Opened += (_, _) => password.Focus();

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                password,
                new TextBlock { Text = error, Foreground = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B)), TextWrapping = TextWrapping.Wrap, IsVisible = error is not null },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, ok },
                },
            },
        };
    }
}
