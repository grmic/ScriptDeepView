using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ScriptDeepView.Desktop.Views;

/// <summary>
/// Redimensionnement des colonnes de tous les tableaux. Tant qu'une colonne a une largeur proportionnelle (« * »), le DataGrid prend
/// aux autres la place donnée à celle qu'on élargit, jusqu'à les masquer. Dès que l'utilisateur saisit un bord, les largeurs affichées
/// deviennent donc fixes : seule la colonne choisie change, et le tableau défile si tout ne tient plus.
/// </summary>
internal static class ColumnResizing
{
    /// <summary>Zone de saisie du bord d'un en-tête, la même que celle du DataGrid.</summary>
    private const double EdgeWidth = 5;

    private static bool s_registered;

    public static void Register()
    {
        if (!s_registered)
        {
            s_registered = true;
            InputElement.PointerPressedEvent.AddClassHandler<DataGrid>(OnPointerPressed, RoutingStrategies.Tunnel);
        }
    }

    private static void OnPointerPressed(DataGrid grid, PointerPressedEventArgs e)
    {
        if (!grid.CanUserResizeColumns || (e.Source as Avalonia.Visual)?.FindAncestorOfType<DataGridColumnHeader>(includeSelf: true) is not { } header)
        {
            return;
        }

        var x = e.GetPosition(header).X;
        if (x > EdgeWidth && x < header.Bounds.Width - EdgeWidth)
        {
            // Clic au milieu : tri ou déplacement de la colonne.
            return;
        }

        foreach (var column in grid.Columns.Where(c => c.IsVisible && c.Width.IsStar))
        {
            column.Width = new DataGridLength(column.ActualWidth);
        }
    }
}
