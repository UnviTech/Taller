using Avalonia.Controls;

namespace Taller.App.Views;

internal static class FocusExtensions
{
    /// <summary>
    /// Un botón que se desactiva pierde el foco, y al terminar habría que recorrer la ventana con el tabulador.
    /// Esto se lo da a otro, si nadie más lo ha cogido entre tanto.
    /// </summary>
    public static void FocusIfLost(this Control control)
    {
        if (control.IsEffectivelyVisible && TopLevel.GetTopLevel(control)?.FocusManager?.GetFocusedElement() is null or Window)
            control.Focus();
    }
}
