using Avalonia.Controls;
using Avalonia.Input;

namespace Taller.App.Views;

/// <summary>Pregunta con varios botones. Devuelve la posición del elegido, o null si se cancela (Escape o cerrar).</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog() => InitializeComponent();

    /// <param name="options">El último es siempre cancelar y es el que tiene el foco: Intro por descuido no hace nada.</param>
    public static Task<int?> AskAsync(Window owner, string title, string message, params string[] options)
    {
        var dialog = new ConfirmDialog { Title = title };
        dialog.MessageText.Text = message;
        for (var i = 0; i < options.Length; i++)
        {
            var (choice, isCancel) = (i, i == options.Length - 1);
            var button = new Button { Content = options[i], IsCancel = isCancel };
            button.Click += (_, _) => dialog.Close(isCancel ? null : (int?)choice);
            dialog.Buttons.Children.Add(button);
        }
        dialog.Opened += (_, _) => dialog.Buttons.Children[^1].Focus(NavigationMethod.Tab);
        return dialog.ShowDialog<int?>(owner);
    }
}
