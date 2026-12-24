using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Taller.App.Views;

internal static class FocusExtensions
{
    /// <summary>
    /// Un botón que se desactiva pierde el foco, y al terminar habría que recorrer la ventana con el tabulador.
    /// Esto se lo da a otro, si no está ya en algún control de la misma pestaña.
    /// </summary>
    public static void FocusIfLost(this Control control)
    {
        // Avalonia a veces deja el foco en nada y a veces en la cabecera de la pestaña.
        var focused = TopLevel.GetTopLevel(control)?.FocusManager?.GetFocusedElement() as Visual;
        if (control.IsEffectivelyVisible && control.FindAncestorOfType<UserControl>() is { } view
            && (focused is null || !view.IsVisualAncestorOf(focused)))
            control.Focus();
    }
}
