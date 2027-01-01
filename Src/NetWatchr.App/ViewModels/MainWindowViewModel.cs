using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetWatchr.App.Services;
using NetWatchr.Core.Presentation;
using NetWatchr.Core.Updates;

namespace NetWatchr.App.ViewModels;

/// <summary>
/// The main window. Thin by rule: what the banner and the update line say comes from Core
/// (<see cref="UpdateBanner"/>, <see cref="UpdateStatusText"/>), so it is tested without a window.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    /// <summary>The monitor is pumped every tick and the page refreshed every <see cref="TicksPerRefresh"/>th.</summary>
    public const int TicksPerRefresh = 3;

    private readonly AppHost _host;
    private int _ticks;

    public MainWindowViewModel(AppHost host)
    {
        _host = host;
        Sessions = new SessionsViewModel(host.Monitor, host.Time, host.Launcher, host.Log);
        Games = new GamesViewModel(host);
        Settings = new SettingsViewModel(host, Games);
        Games.Launching += () => SelectedTab = SessionsTab;
        RecordingText = host.RecordingsFolder is null ? "Not recording." : "Recording every session (the newest 50 or 2 GB are kept).";
        Notice = host.SettingsProblem is { } problem ? SettingsNotice.Text(problem) : null;
        host.Updates.StateChanged += Show;
        Show(host.Updates.State);
    }

    /// <summary>Something that went wrong at start and Matt should know, shown until he closes it; null hides it.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    public bool CanShowKeptSettings => _host.SettingsProblem?.KeptAs is not null;

    [RelayCommand]
    private void ShowKeptSettings()
    {
        _host.Log.UserAction("open the settings folder");
        if (Path.GetDirectoryName(_host.SettingsProblem?.KeptAs) is { Length: > 0 } folder)
            OpenFolder?.Invoke(folder);
    }

    [RelayCommand]
    private void CloseNotice()
    {
        _host.Log.UserAction("close the notice");
        Notice = null;
    }

    public SessionsViewModel Sessions { get; }

    public GamesViewModel Games { get; }

    public SettingsViewModel Settings { get; }

    public const int SessionsTab = 0;
    public const int GamesTab = 1;
    public const int SettingsTab = 2;

    /// <summary>The page shown: Sessions, Games or Settings.</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    public string RecordingText { get; }

    public string PlaytestLimitText { get; } = "All games together keep 2 GB of sessions. Past that the oldest are deleted, never one from the last day. "
        + "To keep a session for good, put a file named " + NetWatchr.Platform.RecordingStore.PinnedMarker + " in its folder.";

    [RelayCommand]
    private void OpenPlaytests()
    {
        _host.Log.UserAction("open playtests");
        Directory.CreateDirectory(NetWatchr.Platform.AppPaths.Playtests);
        OpenFolder?.Invoke(NetWatchr.Platform.AppPaths.Playtests);
    }

    public bool CanOpenRecordings => _host.RecordingsFolder is not null;

    /// <summary>Asks the shell to show a folder (the app sets it; tests leave it alone).</summary>
    public Action<string>? OpenFolder { get; set; }

    /// <summary>
    /// Called by the window's timer (about ten times a second): reads what the game processes sent, and refreshes
    /// the page a few times a second.
    /// </summary>
    public void Tick()
    {
        _host.Monitor.Pump();
        if (++_ticks % TicksPerRefresh == 0)
            Sessions.Refresh();
    }

    [RelayCommand]
    private void OpenRecordings()
    {
        _host.Log.UserAction("open recordings");
        if (_host.RecordingsFolder is { } folder)
        {
            Directory.CreateDirectory(folder);
            OpenFolder?.Invoke(folder);
        }
    }

    public string Title { get; } = "NetWatchr v" + AppHost.Version;

    [ObservableProperty]
    public partial UpdateBanner? Banner { get; private set; }

    [ObservableProperty]
    public partial UpdateStatusText UpdateText { get; private set; } = UpdateStatusText.From(new UpdateState(UpdateStatus.Idle));

    [RelayCommand]
    private Task CheckForUpdates()
    {
        _host.Log.UserAction("check for updates");
        return _host.Updates.CheckAsync();
    }

    [RelayCommand]
    private void InstallUpdate()
    {
        _host.Log.UserAction("restart and install the update");
        _host.Updates.Install();
    }

    private void Show(UpdateState state)
    {
        Banner = UpdateBanner.From(state);
        UpdateText = UpdateStatusText.From(state);
    }
}
