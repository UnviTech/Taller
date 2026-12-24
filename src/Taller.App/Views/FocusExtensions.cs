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
        if (control.IsFocusOutside())
            control.Focus();
    }

    /// <summary>Si el control se ve y el foco no está en ninguno de su misma pestaña.</summary>
    public static bool IsFocusOutside(this Control control)
    {
        // Avalonia a veces deja el foco en nada y a veces en la cabecera de la pestaña.
        var focused = TopLevel.GetTopLevel(control)?.FocusManager?.GetFocusedElement() as Visual;
        return control.IsEffectivelyVisible && control.FindAncestorOfType<UserControl>() is { } view
            && (focused is null || !view.IsVisualAncestorOf(focused));
    }

    /// <summary>El propio botón o, si está desactivado, el siguiente de su grupo que se pueda pulsar.</summary>
    public static Button? FindUsable(this Button button)
    {
        var group = (button.Parent as Panel)?.Children.OfType<Button>().ToList() ?? [];
        var position = group.IndexOf(button);
        return button.IsEffectivelyEnabled ? button
            : group.Skip(position + 1).Concat(group.Take(position)).FirstOrDefault(x => x.IsEffectivelyEnabled);
    }
}
