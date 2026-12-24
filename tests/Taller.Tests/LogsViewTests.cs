using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Taller.App.ViewModels;
using Taller.App.Views;
using Taller.Core.Logs;

namespace Taller.Tests;

public class LogsViewTests
{
    // Avalonia solo se puede iniciar una vez por proceso, y todo ocurre en su propio hilo.
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    private static class TestApp
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<Taller.App.App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }

    private static readonly Point OverTheList = new(300, 300);

    private static Task InWindowAsync(int lines, Action<Window, LogsViewModel, LogBuffer, ScrollViewer> test) => Session.Dispatch(() =>
    {
        var buffer = new LogBuffer();
        Add(buffer, lines);
        var viewModel = new LogsViewModel(buffer);
        var window = new Window { Width = 900, Height = 600, Content = new LogsView { DataContext = viewModel } };
        window.Show();
        Refresh(viewModel);
        var scroll = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.Name == "LineList")
            .GetVisualDescendants().OfType<ScrollViewer>().First();
        test(window, viewModel, buffer, scroll);
        window.Close();
    }, TestContext.Current.CancellationToken);

    private static void Add(LogBuffer buffer, int count)
    {
        for (var i = 0; i < count; i++)
            buffer.Add($"Línea {i}");
    }

    private static void Refresh(LogsViewModel viewModel)
    {
        viewModel.Update();
        Dispatcher.UIThread.RunJobs();
    }

    private static bool AtEnd(ScrollViewer x) => x.Offset.Y > 0 && x.Offset.Y >= x.Extent.Height - x.Viewport.Height - 2;

    [Fact]
    public Task Follows_the_end_even_when_old_lines_are_dropped() => InWindowAsync(4990, (_, viewModel, buffer, scroll) =>
    {
        Assert.True(AtEnd(scroll));
        for (var i = 0; i < 20; i++)
        {
            Add(buffer, 100); // Pasa de 5.000: se van quitando las primeras.
            Refresh(viewModel);
            Assert.True(viewModel.IsFollowing && AtEnd(scroll), $"Ha dejado de seguir en la tanda {i}");
        }
        Assert.Equal(5000, viewModel.Lines.Count);
    });

    [Fact]
    public Task Scrolling_up_freezes_the_list_and_going_back_resumes() => InWindowAsync(5000, (window, viewModel, buffer, scroll) =>
    {
        window.MouseWheel(OverTheList, new Vector(0, 3));
        Dispatcher.UIThread.RunJobs();
        Assert.False(viewModel.IsFollowing);

        var (offset, firstLine) = (scroll.Offset, viewModel.Lines[0].Number);
        Add(buffer, 3000);
        Refresh(viewModel);
        Assert.Equal((offset, firstLine, 3000), (scroll.Offset, viewModel.Lines[0].Number, viewModel.Pending));
        Assert.Contains("3000 nuevas", viewModel.FollowText);

        window.MouseWheel(OverTheList, new Vector(0, -50));
        Dispatcher.UIThread.RunJobs();
        Refresh(viewModel);
        Assert.True(viewModel.IsFollowing && AtEnd(scroll));
        Assert.Equal(7999, viewModel.Lines[^1].Number);
    });

    [Fact]
    public Task Clicking_a_line_stops_following_and_selects_it_for_copying() => InWindowAsync(200, (window, viewModel, _, _) =>
    {
        window.MouseDown(OverTheList, MouseButton.Left);
        window.MouseUp(OverTheList, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.False(viewModel.IsFollowing);
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.Name == "LineList");
        var line = Assert.Single(list.SelectedItems!.OfType<LogLine>());
        Assert.Equal(line.Text, viewModel.GetText([line]));
    });

    [Fact]
    public Task Search_filters_old_and_new_lines_and_clear_empties() => InWindowAsync(100, (_, viewModel, buffer, _) =>
    {
        viewModel.Filter = "LÍNEA 7";
        Assert.Equal(11, viewModel.Lines.Count); // 7 y 70-79
        buffer.Add("otra");
        buffer.Add("línea 7 bis");
        Refresh(viewModel);
        Assert.Equal(12, viewModel.Lines.Count);

        viewModel.ClearCommand.Execute(null);
        Assert.Empty(viewModel.Lines);
        viewModel.Filter = "";
        Assert.Empty(viewModel.Lines);
    });
}
