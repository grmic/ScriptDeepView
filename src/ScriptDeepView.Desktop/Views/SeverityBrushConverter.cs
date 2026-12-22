using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace ScriptDeepView.Desktop.Views;

/// <summary>Couleur de la pastille d'une gravité (nom de la valeur de <c>Severity</c>).</summary>
public sealed class SeverityBrushConverter : IValueConverter
{
    private static readonly IBrush Critical = new SolidColorBrush(Color.Parse("#8B1E3F"));
    private static readonly IBrush High = new SolidColorBrush(Color.Parse("#C0392B"));
    private static readonly IBrush Medium = new SolidColorBrush(Color.Parse("#B9770E"));
    private static readonly IBrush Low = new SolidColorBrush(Color.Parse("#2E86C1"));
    private static readonly IBrush Info = new SolidColorBrush(Color.Parse("#6C7A89"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value as string) switch
    {
        "Critical" => Critical,
        "High" => High,
        "Medium" => Medium,
        "Low" => Low,
        _ => Info,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
