using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NetWatchr.App.Services;
using NetWatchr.App.ViewModels;
using NetWatchr.Core.Games;
using NetWatchr.Core.Settings;

namespace NetWatchr.App.Views;

/// <summary>
/// The main window. Remembers where it was and how wide the process list is (StreamWall's placement rules: back where
/// it was if that's still on a monitor, else centered), and keeps the event and flag lists on their newest line
/// unless you've scrolled up to read.
/// </summary>
public sealed partial class MainWindow : Window
{
    /// <summary>A move or resize is saved once it has stopped for this long (one save per drag).</summary>
    public static readonly TimeSpan SaveAfter = TimeSpan.FromMilliseconds(500);

    private WindowPlacement? _lastNormal;
    private bool _placing;
    private int _moveGeneration;

    public MainWindow()
    {
        InitializeComponent();
        Opened += (_, _) => OnOpened();
        PositionChanged += (_, _) => Moved();
        SizeChanged += (_, _) => Moved();
        Closing += (_, _) => SavePlacement();
        GameList.AddHandler(ContextRequestedEvent, GameMenuAsked, RoutingStrategies.Tunnel);
        GameList.AddHandler(PointerPressedEvent, GamePressed, RoutingStrategies.Tunnel);
        GameList.AddHandler(PointerMovedEvent, GameDragged, RoutingStrategies.Tunnel);
        GameList.AddHandler(PointerReleasedEvent, GameReleased, RoutingStrategies.Tunnel);
    }

    /// <summary>How far the pointer moves with the button down before a press becomes a drag (a click stays a click).</summary>
    public const double DragAfter = 4;

    private GameRowViewModel? _pressedGame;
    private Point _pressedAt;
    private bool _draggingGame;

    private void GamePressed(object? sender, PointerPressedEventArgs e)
    {
        _pressedGame = e.GetCurrentPoint(GameList).Properties.IsLeftButtonPressed ? GameUnder(e.Source) : null;
        _pressedAt = e.GetPosition(GameList);
        _draggingGame = false;
    }

    // The menu is for the game under the pointer, or the selected one when the keyboard asks; empty space has none.
    private void GameMenuAsked(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel { Games: { } games })
            return;
        if (e.TryGetPosition(GameList, out _) && GameUnder(e.Source) is var row)
        {
            if (row is null)
                e.Handled = true;
            else
                games.SelectedGame = row;
        }
    }

    // Dragging a game over another moves it there, live, so the list shows where it'll land.
    private void GameDragged(object? sender, PointerEventArgs e)
    {
        if (_pressedGame is not { } dragged || DataContext is not MainWindowViewModel { Games: { } games })
            return;
        Point at = e.GetPosition(GameList);
        if (!_draggingGame)
        {
            if (Math.Abs(at.X - _pressedAt.X) < DragAfter && Math.Abs(at.Y - _pressedAt.Y) < DragAfter)
                return;
            _draggingGame = true;
            e.Pointer.Capture(GameList);
        }
        if (GameUnder(GameList.InputHitTest(at) as Visual) is { } over && over != dragged)
            games.MoveGame(dragged, games.Games.IndexOf(over));
    }

    private void GameReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_draggingGame && _pressedGame is { } dragged && DataContext is MainWindowViewModel { Games: { } games })
        {
            e.Pointer.Capture(null);
            games.FinishMove(dragged);
        }
        _pressedGame = null;
        _draggingGame = false;
    }

    private static GameRowViewModel? GameUnder(object? source) =>
        source is Visual visual
            ? visual.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<GameRowViewModel>().FirstOrDefault()
            : null;

    /// <summary>Where the placement is read and saved; null means it isn't remembered.</summary>
    public AppHost? Host { get; set; }

    /// <summary>Puts the window back where it was, and the process list at its width.</summary>
    public void RestorePlacement()
    {
        if (Host is not { } host)
            return;
        SessionsGrid.ColumnDefinitions[0].Width = new GridLength(host.Settings.ProcessListWidth);
        WindowPlacement? placement = WindowPlacementRules.Restore(host.Settings.Window, ScreenAreas(), MinWidth, MinHeight);
        if (placement is null)
            return;

        _placing = true;
        try
        {
            if (WindowState != WindowState.Normal)
                WindowState = WindowState.Normal;
            Position = new PixelPoint(placement.X, placement.Y);
            Width = placement.Width;
            Height = placement.Height;
            _lastNormal = placement with { Maximized = false };
            if (placement.Maximized)
                WindowState = WindowState.Maximized;
        }
        finally
        {
            Dispatcher.UIThread.Post(() => _placing = false, DispatcherPriority.Background);
        }
    }

    /// <summary>Saves where the window is now (normal bounds, or maximized keeping the last normal ones) and the list's width.</summary>
    public void SavePlacement()
    {
        if (Host is not { } host || _placing)
            return;
        WindowPlacement? placement = WindowState switch
        {
            WindowState.Normal => _lastNormal = new WindowPlacement(Position.X, Position.Y, Math.Round(ClientSize.Width), Math.Round(ClientSize.Height)),
            // On whichever monitor it's maximized on now, which may not be the one its normal bounds were on.
            WindowState.Maximized => WindowPlacementRules.Maximized(_lastNormal, Position.X, Position.Y, ScreenAreas(), MinWidth, MinHeight),
            _ => null, // minimized: keep what's saved
        };
        double listWidth = SessionsGrid.ColumnDefinitions[0].ActualWidth;
        host.UpdateSettings(s => s with
        {
            Window = placement ?? s.Window,
            ProcessListWidth = listWidth > 0 ? Math.Round(listWidth) : s.ProcessListWidth,
        });
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
            Moved();
    }

    private void Moved()
    {
        if (_placing || !IsVisible)
            return;
        _ = SaveLaterAsync(++_moveGeneration);
    }

    private async Task SaveLaterAsync(int generation)
    {
        await Task.Delay(SaveAfter);
        if (generation == _moveGeneration)
            SavePlacement();
    }

    private IReadOnlyList<ScreenArea> ScreenAreas() =>
        [.. Screens.All.Select(s => new ScreenArea(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height, s.Scaling, s.IsPrimary))];

    private void OnOpened()
    {
        RestorePlacement();
        if (DataContext is MainWindowViewModel vm)
        {
            FollowNewest(EventList, vm.Sessions.Events);
            FollowNewest(FlagList, vm.Sessions.Flags);
            FollowNewest(GameOutput, vm.Games.Output);
            vm.Settings.PickFolder = PickFolderAsync;
            vm.Games.MonitorArea = MonitorArea;
            IReadOnlyList<Avalonia.Platform.Screen> screens = Screens.All;
            vm.Games.ShowMonitors(
                [.. screens.Select((s, i) => (i + 1) + ": " + s.Bounds.Width + " x " + s.Bounds.Height + (s.IsPrimary ? " (primary)" : ""))],
                Math.Max(0, screens.ToList().FindIndex(s => s.IsPrimary)));
        }
    }

    /// <summary>A folder from Windows' folder picker, opened at <paramref name="start"/>.</summary>
    private async Task<string?> PickFolderAsync(string title, string? start)
    {
        IStorageFolder? from = Directory.Exists(start) ? await StorageProvider.TryGetFolderFromPathAsync(start) : null;
        IReadOnlyList<IStorageFolder> picked = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title, AllowMultiple = false, SuggestedStartLocation = from });
        return picked.Count == 0 ? null : picked[0].TryGetLocalPath();
    }

    /// <summary>A monitor's working area (the screen less the taskbar), in screen pixels.</summary>
    private WindowRect? MonitorArea(int index)
    {
        IReadOnlyList<Avalonia.Platform.Screen> screens = Screens.All;
        if (index < 0 || index >= screens.Count)
            return null;
        PixelRect area = screens[index].WorkingArea;
        return new WindowRect(area.X, area.Y, area.Width, area.Height);
    }

    /// <summary>
    /// Keeps a list on its newest (last) line as lines arrive, like a console; once you scroll up to read, it stays
    /// where you are until you scroll back to the bottom.
    /// </summary>
    private static void FollowNewest<T>(ListBox list, System.Collections.ObjectModel.ObservableCollection<T> items)
    {
        bool atBottom = true;
        list.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) =>
        {
            if (list.Scroll is ScrollViewer viewer)
                atBottom = viewer.Offset.Y >= viewer.Extent.Height - viewer.Viewport.Height - 4;
        });
        items.CollectionChanged += (_, change) =>
        {
            if (change.Action == NotifyCollectionChangedAction.Reset || items.Count == 0)
                atBottom = true;
            if (atBottom && items.Count > 0)
                Dispatcher.UIThread.Post(() => list.ScrollIntoView(items.Count - 1), DispatcherPriority.Background);
        };
    }
}
