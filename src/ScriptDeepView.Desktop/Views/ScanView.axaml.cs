using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Desktop.Views;

public sealed partial class ScanView : UserControl
{
    private ScanViewModel? _vm;

    public ScanView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.Terminal.Lines.CollectionChanged -= OnTerminalChanged;
            }

            _vm = DataContext as ScanViewModel;
            if (_vm is not null)
            {
                _vm.Terminal.Lines.CollectionChanged += OnTerminalChanged;
            }
        };
    }

    /// <summary>Le terminal suit la dernière ligne, comme une console.</summary>
    private void OnTerminalChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || sender is not ICollection<TerminalLine> lines)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (lines.Count > 0 && TerminalList is { } list)
            {
                list.ScrollIntoView(lines.Count - 1);
            }
        }, DispatcherPriority.Background);
    }
}
