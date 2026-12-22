using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ScriptDeepView.Desktop.Views;

public sealed partial class UpdateWindow : Window
{
    public UpdateWindow() => InitializeComponent();

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
