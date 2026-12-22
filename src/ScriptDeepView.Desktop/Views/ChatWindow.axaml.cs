using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Desktop.Views;

/// <summary>Fenêtre de discussion avec le modèle sur un script.</summary>
public sealed partial class ChatWindow : Window
{
    private bool _atEnd = true;

    public ChatWindow()
    {
        InitializeComponent();
        // Avant la zone de texte, qui insère sinon une ligne.
        Question.AddHandler(KeyDownEvent, OnQuestionKeyDown, RoutingStrategies.Tunnel);
        Scroll.ScrollChanged += OnScrollChanged;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Question.Focus();
        Question.CaretIndex = Question.Text?.Length ?? 0;
    }

    /// <summary>Entrée envoie la question, Maj+Entrée ajoute une ligne.</summary>
    private void OnQuestionKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && DataContext is ChatViewModel vm)
        {
            e.Handled = true;
            if (vm.SendCommand.CanExecute(null))
            {
                _atEnd = true;
                vm.SendCommand.Execute(null);
            }
        }
    }

    /// <summary>Suit la réponse, sauf si l'utilisateur est remonté dans la discussion.</summary>
    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
        {
            if (_atEnd)
            {
                Scroll.ScrollToEnd();
            }

            return;
        }

        _atEnd = Scroll.Offset.Y + Scroll.Viewport.Height >= Scroll.Extent.Height - 20;
    }
}
