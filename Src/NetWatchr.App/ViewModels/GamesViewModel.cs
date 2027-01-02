using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetWatchr.App.Services;
using NetWatchr.Core.Games;
using NetWatchr.Core.Presentation;
using NetWatchr.Platform;

namespace NetWatchr.App.ViewModels;

/// <summary>A game folder in the list: what its project says, or why it isn't one.</summary>
public sealed partial class GameRowViewModel(string folder, string? rememberedName = null) : ObservableObject
{
    private string? _lastName = rememberedName;

    public string Folder { get; } = folder;

    [ObservableProperty]
    public partial GameProject? Game { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = folder;

    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    /// <summary>Matt hid it: only the Hidden and All filters list it.</summary>
    [ObservableProperty]
    public partial bool Hidden { get; set; }

    /// <summary>Reads the project again (it may have been bumped, upgraded or moved).</summary>
    public void Reload(Func<string, (GameProject? Game, string? Problem)> load)
    {
        (GameProject? game, string? problem) = load(Folder);
        Game = game;
        _lastName = game?.Product ?? _lastName;
        Title = _lastName ?? Path.GetFileName(Folder.TrimEnd('\\', '/'));
        Detail = game is null
            ? "Not usable: " + problem
            : "v" + game.Version + "  |  " + game.Engine + " " + game.EngineVersion + "  |  " + (game.Unsupported is not null ? "can't be started from here yet" : game.Networked ? "networked" : "not networked (nothing to launch)");
    }
}

/// <summary>Whether to build before launching, and how.</summary>
public enum BuildFirst
{
    No,
    Development,
    Release,
}

/// <summary>
/// The Games page: the games in Matt's games folder, and building and launching the selected one. Presentation only: building is
/// <see cref="GameBuilder"/>'s and launching <see cref="Launcher"/>'s, the same the CLI runs.
/// </summary>
public sealed partial class GamesViewModel : ObservableObject
{
    public const int OutputKept = 300;

    private readonly AppHost _host;
    private readonly Func<string, (GameProject? Game, string? Problem)> _load;
    private readonly Func<IEnumerable<string>, IReadOnlyList<string>> _discover;
    private CancellationTokenSource? _work;

    public GamesViewModel(AppHost host, Func<string, (GameProject? Game, string? Problem)>? load = null,
        Func<IEnumerable<string>, IReadOnlyList<string>>? discover = null)
    {
        _host = host;
        _load = load ?? GameProjectLoader.Load;
        _discover = discover ?? GameDiscovery.Find;
        string? gamesFolder = host.Settings.GamesFolder ?? GameDiscovery.GuessGamesFolder(host.Settings.GameFolders);
        host.UpdateSettings(s => s with { GamesFolder = gamesFolder, AppsFolder = s.AppsFolder ?? GameDiscovery.GuessAppsFolder(gamesFolder) });
        foreach (string folder in host.Settings.GameFolders.Union(host.Settings.HiddenGames, StringComparer.OrdinalIgnoreCase))
            _all.Add(Row(folder));
        FindGames();
        LaunchPlan plan = host.Settings.Launch;
        Clients = plan.Clients;
        Headless = plan.Headless;
        Bots = plan.Bots;
        LatencyMs = plan.LatencyMs;
        LossPercent = plan.LossPercent;
        Multiplayer = host.Settings.Multiplayer;
        ShowBuildFirst();
    }

    /// <summary>Why the selected game's build is stale, or null (<see cref="BuildFreshness"/>; tests set their own).</summary>
    public Func<GameProject, string?> StaleBuild { get; set; } = BuildFreshness.Problem;

    /// <summary>The stale build already warned about (its file and time): starting again uses it anyway.</summary>
    private string? _staleWarned;

    /// <summary>Set while the selected game's saved choice is shown, so showing it doesn't save it again.</summary>
    private bool _showingBuildFirst;

    /// <summary>Every game in Matt's order, hidden ones in their places.</summary>
    private readonly List<GameRowViewModel> _all = [];

    /// <summary>The games the filter lists.</summary>
    public ObservableCollection<GameRowViewModel> Games { get; } = [];

    public IReadOnlyList<GameFilter> Filters { get; } = GameFilter.Choices;

    /// <summary>Which games are listed. Not remembered: NetWatchr always starts with every game that isn't hidden.</summary>
    [ObservableProperty]
    public partial GameFilter Filter { get; set; } = GameFilter.NotHidden;

    partial void OnFilterChanged(GameFilter value) => ShowGames();

    /// <summary>The selected game's name, or why there is none.</summary>
    public string Heading => SelectedGame?.Title
        ?? (_all.Count == 0 ? "No games yet. Choose your games folder in Settings." : "No games match the filter.");

    /// <summary>What the list's right-click menu does to the selected game.</summary>
    public string HideText => SelectedGame?.Hidden == true ? "Unhide" : "Hide";

    public ObservableCollection<string> Output { get; } = [];

    public IReadOnlyList<BuildFirst> BuildChoices { get; } = [BuildFirst.No, BuildFirst.Development, BuildFirst.Release];

    /// <summary>Raised as a launch starts its processes (the window shows the Sessions page).</summary>
    public event Action? Launching;

    /// <summary>Raised once the folders have been looked through again.</summary>
    public event Action? Refreshed;

    /// <summary>A monitor's working area by its index (the window knows the monitors; null: don't place windows).</summary>
    public Func<int, WindowRect?>? MonitorArea { get; set; }

    /// <summary>The monitors, as the window lists them ("1: 2560 x 1400 (primary)").</summary>
    public ObservableCollection<string> Monitors { get; } = [];

    /// <summary>The monitor client windows are tiled on.</summary>
    [ObservableProperty]
    public partial int TileMonitor { get; set; } = -1;

    partial void OnTileMonitorChanged(int value)
    {
        if (value >= 0)
            _host.UpdateSettings(s => s with { TileMonitor = value });
    }

    /// <summary>The window fills the monitor list; the saved choice is kept if that monitor still exists.</summary>
    public void ShowMonitors(IReadOnlyList<string> monitors, int primary)
    {
        Monitors.Clear();
        foreach (string monitor in monitors)
            Monitors.Add(monitor);
        int saved = _host.Settings.TileMonitor ?? primary;
        TileMonitor = saved >= 0 && saved < monitors.Count ? saved : primary;
    }

    private WindowRect? TileArea() => TileMonitor >= 0 ? MonitorArea?.Invoke(TileMonitor) : null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(HideGameCommand), nameof(BuildDevelopmentCommand), nameof(BuildReleaseCommand), nameof(LaunchCommand), nameof(RelaunchCommand), nameof(PlayCommand), nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(RunsByItself), nameof(SinglePlayerNote), nameof(Heading), nameof(HideText))]
    public partial GameRowViewModel? SelectedGame { get; set; }

    partial void OnSelectedGameChanged(GameRowViewModel? value) => ShowBuildFirst();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BuildDevelopmentCommand), nameof(BuildReleaseCommand), nameof(LaunchCommand), nameof(RelaunchCommand), nameof(PlayCommand), nameof(CancelCommand), nameof(StartCommand))]
    public partial bool Busy { get; private set; }

    /// <summary>
    /// What Start starts (Matt, 2026-12-16: "Just choose if you want SP or MP and then choose your options based on your
    /// choice"): a multiplayer session (a server and clients), or single player. Remembered.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SinglePlayer))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool Multiplayer { get; set; }

    partial void OnMultiplayerChanged(bool value) => _host.UpdateSettings(s => s with { Multiplayer = value });

    /// <summary>The other choice of <see cref="Multiplayer"/>, for the page's two options.</summary>
    public bool SinglePlayer
    {
        get => !Multiplayer;
        set => Multiplayer = !value;
    }

    private bool CanStart() => Multiplayer ? CanLaunch() : CanPlay();

    /// <summary>Starts what the page's choice says: <see cref="Launch"/> for multiplayer, <see cref="Play"/> for single player.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task Start() => Multiplayer ? Launch() : Play();

    [ObservableProperty]
    public partial int Clients { get; set; }

    [ObservableProperty]
    public partial bool Headless { get; set; }

    [ObservableProperty]
    public partial bool Bots { get; set; }

    [ObservableProperty]
    public partial int LatencyMs { get; set; }

    [ObservableProperty]
    public partial int LossPercent { get; set; }

    [ObservableProperty]
    public partial BuildFirst BuildFirst { get; set; } = BuildFirst.No;

    /// <summary>A game's Build first is its own, and kept between runs.</summary>
    partial void OnBuildFirstChanged(BuildFirst value)
    {
        if (_showingBuildFirst || SelectedGame is not { } row)
            return;
        string choice = value.ToString().ToLowerInvariant();
        _host.UpdateSettings(s => s with
        {
            BuildFirst = new Dictionary<string, string>(s.BuildFirst, StringComparer.OrdinalIgnoreCase) { [row.Folder] = choice },
        });
    }

    private void ShowBuildFirst()
    {
        _showingBuildFirst = true;
        try
        {
            BuildFirst = SelectedGame is { } row && _host.Settings.BuildFirst.TryGetValue(row.Folder, out string? saved)
                && Enum.TryParse(saved, ignoreCase: true, out BuildFirst choice) ? choice
                // An Unreal build with nothing changed takes seconds, so it's always made unless Matt says otherwise.
                : SelectedGame?.Game?.Engine == GameEngine.Unreal ? BuildFirst.Development : BuildFirst.No;
        }
        finally
        {
            _showingBuildFirst = false;
        }
    }

    /// <summary>
    /// False, with a warning, the first time a stale build would be used as it is; true once warned about that same
    /// build, or when it's current or about to be built.
    /// </summary>
    private bool BuildIsFreshOrWarned(GameProject game)
    {
        if (BuildFirst != BuildFirst.No || StaleBuild(game) is not { } problem)
            return true;
        string build = game.BuildOutput + "@" + File.GetLastWriteTimeUtc(game.BuildOutput).Ticks.ToString(CultureInfo.InvariantCulture);
        if (_staleWarned == build)
            return true;
        _staleWarned = build;
        _host.Log.UserAction("warned of a stale build: " + problem);
        Say(problem + " Choose Build first: Development to build it, or Start again to use it as it is.");
        return false;
    }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    /// <summary>A seed to replay a single-player session's rolls (its session.started line logged it); 0 for a new one.</summary>
    [ObservableProperty]
    public partial int Seed { get; set; }

    /// <summary>Whether single player is the game alone, rather than a server of it and one client: only then can its rolls be replayed.</summary>
    public bool RunsByItself => SelectedGame?.Game?.Manifest.SinglePlayerOnServer != true;

    public string SinglePlayerNote => SelectedGame?.Game?.Unsupported is { } unsupported ? unsupported : RunsByItself
        ? "Starts the game in a window. Its gameplay lines show in Output; its logs and screenshots go in the session's own folder (Sessions, Folder)."
        : "Starts the game's dedicated server and one client that joins it. The server stops when you close the game. Logs and screenshots go in the session's own folder (Sessions, Folder).";

    private bool CanPlay() => !Busy && !Watching && SelectedGame?.Game is { Unsupported: null };

    /// <summary>
    /// A single-player playtest (the template's play.ps1, as NetWatchr runs it): built as the page's Build first says,
    /// started in a window, its gameplay lines shown here as they happen, saved in its own session folder among the game's playtests when it closes.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanPlay))]
    private Task Play() => Run(async (game, cancel) =>
    {
        _host.Log.UserAction("play " + game.Product + (Seed != 0 ? " (seed " + Seed + ")" : "") + ", build first " + BuildFirst);
        if (BuildFirst != BuildFirst.No && !await Build(game, BuildFirst == BuildFirst.Release ? BuildKind.Release : BuildKind.Development, cancel))
            return;
        if (!File.Exists(game.BuildOutput))
        {
            Say("No build yet: choose Build first, or build it.");
            return;
        }
        if (!BuildIsFreshOrWarned(game))
            return;
        if (game.Manifest.SinglePlayerOnServer)
        {
            await PlayOnServer(game, cancel);
            return;
        }
        Say("Playing " + game.Product + ": its gameplay lines follow; the session is saved when you close the game.");
        // Once the game is up, the page is free and the Sessions page shows it (Matt, 2026-12-16: it stayed here with
        // Cancel lit); the lines keep coming here until it closes.
        var up = new TaskCompletionSource();
        Task<PlayResult> watching = _host.Play.RunAsync(game, new PlayPlan { Seed = Seed != 0 ? Seed : null }, wait: true,
            new Progress<PlayLine>(line => Say((line.Problem ? "! " : "") + line.Text)), CancellationToken.None, player =>
            {
                _host.Launcher.Track(player);
                up.TrySetResult();
            });
        await Task.WhenAny(up.Task, watching);
        Watching = true;
        Launching?.Invoke();
        _ = FinishWatching(watching);
    });

    /// <summary>
    /// Single player as a dedicated server and one client (Matt, 2026-12-27: "If I click single player, I expect to
    /// connect to that as my server"). The page is free once both are up; the server goes when the game does.
    /// </summary>
    private async Task PlayOnServer(GameProject game, CancellationToken cancel)
    {
        Say("Starting a server of " + game.Product + ", then the game...");
        Launching?.Invoke();
        var up = new TaskCompletionSource();
        Task playing = _host.Launcher.PlayAsync(game, new LaunchPlan(), session =>
        {
            Say("Playing. Logs: " + session);
            up.TrySetResult();
        }, cancel);
        try
        {
            // Whatever stopped it from starting is thrown here.
            await await Task.WhenAny(up.Task, playing);
        }
        catch (LaunchRefusedException refused)
        {
            _host.Log.UserAction("launch refused: " + refused.Message);
            Say(refused.Message);
            return;
        }
        Watching = true;
        _ = FinishPlaying(playing);
    }

    private async Task FinishPlaying(Task playing)
    {
        try
        {
            await playing;
            Say("The game closed, and its server with it.");
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            Say("Stopping the server failed: " + _host.Log.Redactor.Redact(exception.Message));
            _host.Log.UiError("games", exception);
        }
        finally
        {
            Watching = false;
        }
    }

    /// <summary>A single-player game started from here is running, its lines still shown here (it doesn't hold the page).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand), nameof(StartCommand))]
    public partial bool Watching { get; private set; }

    private async Task FinishWatching(Task<PlayResult> watching)
    {
        try
        {
            PlayResult result = await watching;
            Say("The game closed. Session saved: " + (result.SessionPath ?? "(none)"));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            Say("Watching the game failed: " + _host.Log.Redactor.Redact(exception.Message));
            _host.Log.UiError("games", exception);
        }
        finally
        {
            Watching = false;
        }
    }

    private LaunchPlan Plan => new LaunchPlan { Clients = Clients, Headless = Headless, Bots = Bots, LatencyMs = LatencyMs, LossPercent = LossPercent }.Valid();

    /// <summary>
    /// A folder in the list: the row it already has, or a new row at the end, or in the place of the same game whose
    /// folder has gone (deleted and cloned again elsewhere: its sessions are kept under its product name, so nothing else
    /// changes; Matt, 2026-12-20).
    /// </summary>
    private GameRowViewModel Include(string folder)
    {
        GameRowViewModel? existing = _all.FirstOrDefault(g => string.Equals(g.Folder, folder, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            return existing;
        existing = Row(folder);
        GameRowViewModel? moved = existing.Game is { } game
            ? _all.FirstOrDefault(g => GameDiscovery.IsGone(g.Folder) && string.Equals(g.Title, game.Product, StringComparison.Ordinal))
            : null;
        if (moved is not null)
        {
            _host.Log.UserAction("game " + existing.Title + " moved from " + moved.Folder + " to " + folder);
            existing.Hidden = moved.Hidden;
            _all[_all.IndexOf(moved)] = existing;
            if (_host.Settings.BuildFirst.TryGetValue(moved.Folder, out string? choice))
                _host.UpdateSettings(s => s with { BuildFirst = new Dictionary<string, string>(s.BuildFirst, StringComparer.OrdinalIgnoreCase) { [folder] = choice } });
        }
        else
        {
            _all.Add(existing);
        }
        return existing;
    }

    /// <summary>
    /// Makes the list match the disk: every game in the games and apps folders (<see cref="GameDiscovery"/>; Matt,
    /// 2026-12-21: "autodiscovers games") hidden ones included, and nothing whose folder is gone (2027-01-01). Runs at
    /// start and on Refresh.
    /// </summary>
    private void FindGames()
    {
        IEnumerable<string> roots = new[] { _host.Settings.GamesFolder, _host.Settings.AppsFolder }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in _discover(roots))
        {
            if (_all.Any(g => string.Equals(g.Folder, folder, StringComparison.OrdinalIgnoreCase)))
                continue;
            GameRowViewModel row = Include(folder);
            _host.Log.UserAction("found game " + row.Title + " in " + folder);
        }
        foreach (GameRowViewModel gone in _all.Where(g => GameDiscovery.IsGone(g.Folder)).ToList())
        {
            _host.Log.UserAction("dropped game " + gone.Title + ": " + gone.Folder + " is gone");
            _all.Remove(gone);
        }
        _host.UpdateSettings(s => s with
        {
            BuildFirst = s.BuildFirst.Where(pair => !GameDiscovery.IsGone(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
        });
        SaveFolders();
        ShowGames();
    }

    /// <summary>
    /// Lists what the filter shows, changing only the rows that differ. The selection stays, or goes to the game that took
    /// its place.
    /// </summary>
    private void ShowGames()
    {
        GameRowViewModel? selected = SelectedGame;
        int at = selected is null ? 0 : Games.IndexOf(selected);
        List<GameRowViewModel> shown = _all.Where(g => Filter.Shows(g.Game, g.Hidden)).ToList();
        foreach (GameRowViewModel row in Games.Except(shown).ToList())
            Games.Remove(row);
        for (int i = 0; i < shown.Count; i++)
        {
            int now = Games.IndexOf(shown[i]);
            if (now < 0)
                Games.Insert(i, shown[i]);
            else if (now != i)
                Games.Move(now, i);
        }
        SelectedGame = selected is not null && Games.Contains(selected) ? selected : Games.Count == 0 ? null : Games[Math.Clamp(at, 0, Games.Count - 1)];
        OnPropertyChanged(nameof(Heading));
    }

    /// <summary>
    /// Moves a game to another place in the list while it's being dragged (Matt, 2026-12-15: "make the games list on
    /// the left sortable", by dragging). It stays selected; <see cref="FinishMove"/> saves the order.
    /// </summary>
    public void MoveGame(GameRowViewModel row, int index)
    {
        int from = Games.IndexOf(row);
        if (from < 0 || index < 0 || index >= Games.Count || from == index)
            return;
        int to = _all.IndexOf(Games[index]);
        _all.Remove(row);
        _all.Insert(to, row);
        Games.Move(from, index);
        SelectedGame = row;
    }

    /// <summary>A drag ended: the order is saved, and kept between runs.</summary>
    public void FinishMove(GameRowViewModel row)
    {
        _host.Log.UserAction("moved game " + row.Title + " to place " + (Games.IndexOf(row) + 1));
        SaveFolders();
    }

    private bool CanHideGame() => SelectedGame is not null;

    /// <summary>Hides the selected game, or shows it again. It keeps its place, and nothing on disk changes.</summary>
    [RelayCommand(CanExecute = nameof(CanHideGame))]
    private void HideGame()
    {
        if (SelectedGame is not { } row)
            return;
        row.Hidden = !row.Hidden;
        _host.Log.UserAction((row.Hidden ? "hid game " : "unhid game ") + row.Title);
        SaveFolders();
        ShowGames();
        OnPropertyChanged(nameof(HideText));
    }

    [RelayCommand]
    private void RefreshGames()
    {
        _host.Log.UserAction("refreshed the games");
        Refresh();
    }

    /// <summary>Takes a folder's games off the list, when another folder is chosen in its place (Refresh adds back any still in reach).</summary>
    public void LeaveFolder(string? folder)
    {
        if (folder is null)
            return;
        string left = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        foreach (GameRowViewModel row in _all.Where(g => string.Equals(Path.GetDirectoryName(Path.GetFullPath(g.Folder)), left, StringComparison.OrdinalIgnoreCase)).ToList())
            _all.Remove(row);
    }

    /// <summary>Reads every listed project again and looks through the folders again.</summary>
    public void Refresh()
    {
        foreach (GameRowViewModel row in _all)
            row.Reload(_load);
        FindGames();
        BuildDevelopmentCommand.NotifyCanExecuteChanged();
        BuildReleaseCommand.NotifyCanExecuteChanged();
        LaunchCommand.NotifyCanExecuteChanged();
        RelaunchCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        Refreshed?.Invoke();
    }

    private bool CanBuild() => !Busy && SelectedGame?.Game is { Unsupported: null };

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task BuildDevelopment() => Run(async (game, cancel) =>
    {
        _host.Log.UserAction("build (development) " + game.Product);
        await Build(game, BuildKind.Development, cancel);
    });

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task BuildRelease() => Run(async (game, cancel) =>
    {
        _host.Log.UserAction("build (release) " + game.Product);
        await Built(_host.Builder.BuildAsync(game, BuildKind.Release, new Progress<string>(Say), cancel));
    });

    private bool CanLaunch() => !Busy && SelectedGame?.Game is { Networked: true };

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private Task Launch() => Run(async (game, cancel) =>
    {
        _host.UpdateSettings(s => s with { Launch = Plan });
        _host.Log.UserAction(F($"launch {game.Product}: {Plan.Clients} client(s), headless {Plan.Headless}, bots {Plan.Bots}, latency {Plan.LatencyMs} ms, loss {Plan.LossPercent}%, build first {BuildFirst}"));
        if (BuildFirst != BuildFirst.No && !await Build(game, BuildFirst == BuildFirst.Release ? BuildKind.Release : BuildKind.Development, cancel))
            return;
        if (!File.Exists(game.BuildOutput))
        {
            Say("No build yet: choose Build first, or build it.");
            return;
        }
        if (!BuildIsFreshOrWarned(game))
            return;
        LaunchPlan plan = Plan;
        Say(F($"Starting a server and {plan.Clients} {(plan.Headless ? "headless " : "")}client(s) of {game.Product}..."));
        // Where the processes are watched: show it as they start.
        Launching?.Invoke();
        try
        {
            string session = await _host.Launcher.StartAsync(game, plan, plan.Headless ? null : TileArea(), cancel);
            Say("Running. Logs: " + session);
        }
        catch (LaunchRefusedException refused)
        {
            // No Docker, or no server build: said plainly, nothing started (Matt, 2026-12-14: refuse and say why).
            _host.Log.UserAction("launch refused: " + refused.Message);
            Say(refused.Message);
        }
    });

    /// <summary>
    /// Stops everything launched, then launches again with the settings on this page: how to change what only applies
    /// when a process starts (clients, bots, headless, the build). Latency and loss also change live (Commands, net.emulate).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private async Task Relaunch()
    {
        _host.Log.UserAction("relaunch");
        if (_host.Launcher.AnyRunning)
            await StopAll();
        await Launch();
    }

    [RelayCommand]
    private async Task StopAll()
    {
        _host.Log.UserAction("stop all");
        if (!_host.Launcher.AnyRunning)
        {
            Say("Nothing NetWatchr launched is running.");
            return;
        }
        Say("Stopping everything NetWatchr launched (clients first, then servers)...");
        IReadOnlyList<(string Label, StopOutcome Outcome)> stops = await _host.Launcher.StopAllAsync(CancellationToken.None);
        Say("Stopped: " + string.Join(", ", stops.Select(s => s.Label + " " + s.Outcome.ToString().ToLowerInvariant())) + ".");
    }

    [RelayCommand]
    private async Task Tile()
    {
        _host.Log.UserAction("tile windows (monitor " + (TileMonitor + 1) + ")");
        if (TileArea() is not { } area)
            return;
        await _host.Launcher.TileAsync(area, CancellationToken.None);
    }

    private bool CanCancel() => Busy;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        _host.Log.UserAction("cancel");
        _work?.Cancel();
    }

    /// <summary>Builds what a session of it runs.</summary>
    private Task<bool> Build(GameProject game, BuildKind kind, CancellationToken cancel) => Built(_host.Builder.BuildForSessionsAsync(game, kind, new Progress<string>(Say), cancel));

    private async Task<bool> Built(Task<BuildResult> building)
    {
        BuildResult result = await building;
        Say("Log: " + result.LogPath);
        return result.Succeeded;
    }

    private async Task Run(Func<GameProject, CancellationToken, Task> work)
    {
        if (SelectedGame?.Game is not { } game || Busy)
            return;
        Busy = true;
        _work = new CancellationTokenSource();
        try
        {
            await work(game, _work.Token);
        }
        catch (OperationCanceledException)
        {
            Say("Canceled.");
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            Say("Failed: " + _host.Log.Redactor.Redact(exception.Message));
            _host.Log.UiError("games", exception);
        }
        finally
        {
            _work.Dispose();
            _work = null;
            Busy = false;
        }
    }

    private void Say(string line)
    {
        string stamped = _host.Time.GetUtcNow().UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + line;
        Output.Add(stamped);
        while (Output.Count > OutputKept)
            Output.RemoveAt(0);
        Status = line;
    }

    private GameRowViewModel Row(string folder)
    {
        var row = new GameRowViewModel(folder, _host.Settings.GameNames.TryGetValue(folder, out string? name) ? name : null)
        {
            Hidden = _host.Settings.HiddenGames.Contains(folder, StringComparer.OrdinalIgnoreCase),
        };
        row.Reload(_load);
        return row;
    }

    private void SaveFolders() => _host.UpdateSettings(s => s with
    {
        GameFolders = _all.Select(g => g.Folder).ToList(),
        HiddenGames = _all.Where(g => g.Hidden).Select(g => g.Folder).ToList(),
        // One that can't be read now (its drive isn't connected) keeps the name it had.
        GameNames = _all.Select(g => (g.Folder, Name: g.Game?.Product ?? s.GameNames.GetValueOrDefault(g.Folder))).Where(g => g.Name is not null)
            .ToDictionary(g => g.Folder, g => g.Name!, StringComparer.OrdinalIgnoreCase),
    });

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
