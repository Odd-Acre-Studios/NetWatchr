using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using NetWatchr.App.Services;
using NetWatchr.App.ViewModels;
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
    }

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
            WindowState.Maximized when _lastNormal is not null => _lastNormal with { Maximized = true },
            _ => null, // minimized, or maximized before any normal bounds are known: keep what's saved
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
        }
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
