using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ScriptDeepView.Desktop.Views;

public partial class FixWindow : Window
{
    public FixWindow() => InitializeComponent();

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
