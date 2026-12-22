using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ScriptDeepView.Desktop.Views;

public partial class IgnoreRuleWindow : Window
{
    public IgnoreRuleWindow()
    {
        InitializeComponent();
        Opened += (_, _) => ReasonBox.Focus();
    }

    private void OnConfirm(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
