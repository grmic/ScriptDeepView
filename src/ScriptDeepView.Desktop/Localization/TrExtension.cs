using Avalonia.Markup.Xaml;

namespace ScriptDeepView.Desktop.Localization;

/// <summary>Texte localisé dans le XAML : <c>Text="{loc:Tr Scan.Start}"</c>. La langue est fixée au démarrage.</summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key) => Key = key;

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Get(Key);
}
