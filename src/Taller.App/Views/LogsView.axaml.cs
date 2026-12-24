using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Taller.App.ViewModels;
using Taller.Core.Logs;

namespace Taller.App.Views;

public partial class LogsView : UserControl
{
    private readonly DispatcherTimer _timer;
    private LogsViewModel? _viewModel;

    public LogsView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => _viewModel?.Update());

        LineList.AddHandler(ScrollViewer.ScrollChangedEvent, OnScrollChanged);
        LineList.SelectionChanged += (_, e) =>
        {
            // Elegir una línea significa que se va a leer: se deja de seguir el final.
            if (e.AddedItems.Count > 0 && _viewModel is not null)
                _viewModel.IsFollowing = false;
        };
        // Tunnel: se recibe antes que el ListBox, que si no usaría Ctrl+C para sí mismo.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    // El DataContext puede llegar después de colocar la vista en la ventana, así que se engancha aquí.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
            _viewModel.ScrollToEndRequested -= ScrollToEnd;
        _viewModel = DataContext as LogsViewModel;
        if (_viewModel is not null)
            _viewModel.ScrollToEndRequested += ScrollToEnd;
    }

    // Se ejecutan al mostrar y al dejar la pestaña: solo se actualiza lo que se está viendo.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void ScrollToEnd()
    {
        if (_viewModel is { Lines.Count: > 0 } viewModel)
            LineList.ScrollIntoView(viewModel.Lines.Count - 1);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        // Si cambia el tamaño del contenido o de la ventana, el movimiento no lo ha hecho la persona.
        if (_viewModel is null || e.Source is not ScrollViewer scroll || e.OffsetDelta.Y == 0 || e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
            return;
        var atEnd = scroll.Offset.Y >= scroll.Extent.Height - scroll.Viewport.Height - 2;
        if (e.OffsetDelta.Y < 0 && !atEnd)
            _viewModel.IsFollowing = false;
        else if (atEnd)
            _viewModel.IsFollowing = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control && LineList.IsKeyboardFocusWithin)
        {
            Copy(sender, e);
            e.Handled = true;
        }
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private async void Copy(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(_viewModel.GetText(LineList.SelectedItems!.OfType<LogLine>()));
    }
}
