using CommunityToolkit.Mvvm.ComponentModel;

namespace ScriptDeepView.Desktop.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    /// <summary>Opération en cours (désactive les commandes concernées, affiche une barre d'attente).</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Message d'état ou d'erreur affiché en bas de l'écran.</summary>
    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial bool StatusIsError { get; set; }

    protected void SetStatus(string? message, bool error = false)
    {
        StatusMessage = message;
        StatusIsError = error;
    }
}

/// <summary>Élément d'une liste de choix : valeur et libellé localisé.</summary>
public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}
