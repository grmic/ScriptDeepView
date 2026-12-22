using Avalonia.Controls;
using Avalonia.Input;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Desktop.Views;

public sealed partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is HistoryViewModel vm && vm.OpenCommand.CanExecute(null))
        {
            vm.OpenCommand.Execute(null);
        }
    }
}
