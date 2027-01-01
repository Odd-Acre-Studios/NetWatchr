using System.Reflection;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;
using NetWatchr.Core.Settings;
using NetWatchr.Core.Updates;
using NetWatchr.Platform;

namespace NetWatchr.App.Services;

/// <summary>
/// The app's services, wired once: the log, the updater and its schedule, the session monitor, the game builder and the
/// launcher (the same ones the CLI runs). The real host writes to <c>%APPDATA%\NetWatchr</c>, reads GitHub releases and watches the machine's
/// game sessions; tests build one on fakes.
/// </summary>
public sealed class AppHost : IDisposable
{
    public AppHost(IDiagSink sink, IUpdater updater, TimeProvider time, bool devCopy, ISessionDirectory sessions,
        ITelemetryConnector connector, IRecordingStore? recordings, string? recordingsFolder, ISettingsStore settings,
        IBuildWorkspace workspace, IProcessHost processes, IWindowArranger windows, IPlayRecords plays, ContainerRegistry? containers = null,
        string? registrationsFolder = null, Func<int>? prunePlaytests = null)
    {
        _prunePlaytests = prunePlaytests;
        _settingsStore = settings;
        Settings = settings.Load();
        Sink = sink;
        DevCopy = devCopy;
        Time = time;
        RecordingsFolder = recordingsFolder;
        Log = new DiagLog(sink, new LogRedactor());
        if (settings.Problem is { } problem)
            Log.SettingsUnreadable(problem.KeptAs);
        Updates = new UpdateService(updater, time, Log);
        Monitor = new SessionMonitor(sessions, connector, recordings, time, Log);
        Builder = new GameBuilder(workspace, time, Log);
        Launcher = new Launcher(processes, windows, Monitor, time, Log, containers ?? new ContainerRegistry(),
            registrationsFolder ?? SessionDirectory.Default);
        Play = new PlaySession(processes, plays, time);
    }

    /// <summary>Single-player playtests (the same session the CLI's play runs).</summary>
    public PlaySession Play { get; }

    /// <summary>Builds games' players (the same builder the CLI uses).</summary>
    public GameBuilder Builder { get; }

    /// <summary>Starts, stops, restarts and tiles game processes (the same launcher the CLI uses).</summary>
    public Launcher Launcher { get; }

    /// <summary>The app's version, as Directory.Build.props set it.</summary>
    public static string Version { get; } =
        typeof(AppHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    private readonly ISettingsStore _settingsStore;

    /// <summary>Deletes the playtest sessions past the limit, saying how many; null leaves them alone (tests).</summary>
    private readonly Func<int>? _prunePlaytests;

    private ITimer? _pruning;

    public static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    private void PrunePlaytests()
    {
        try
        {
            if (_prunePlaytests!() is > 0 and int deleted)
                Log.PlaytestsPruned(deleted);
        }
        catch (Exception exception)
        {
            // On a timer's thread, where anything uncaught would close the app.
            Log.Crashed("playtest cleanup (the next one runs)", exception);
        }
    }

    public IDiagSink Sink { get; }

    /// <summary>What NetWatchr remembers between runs (window placement, pane sizes).</summary>
    public AppSettings Settings { get; private set; }

    /// <summary>Why the settings started as the defaults though there was a file, or null.</summary>
    public SettingsProblem? SettingsProblem => _settingsStore.Problem;

    /// <summary>Changes the settings and saves them, if anything changed.</summary>
    public void UpdateSettings(Func<AppSettings, AppSettings> change)
    {
        AppSettings next = change(Settings);
        if (next == Settings)
            return;
        Settings = next;
        if (!_settingsStore.Save(next))
            Log.SettingsSaveFailed();
    }

    public DiagLog Log { get; }

    public UpdateService Updates { get; }

    public bool DevCopy { get; }

    public TimeProvider Time { get; }

    /// <summary>Every game session on this machine, as the CLI sees them too.</summary>
    public SessionMonitor Monitor { get; }

    /// <summary>Where sessions are recorded, or null when recording is off.</summary>
    public string? RecordingsFolder { get; }

    public static AppHost CreateReal(bool dev)
    {
        AppPaths paths = AppPaths.ForCurrentUser(dev);
        // The servers' containers: the launcher records each, and the directory reads a server's registration as its
        // docker run (a containerized server's own process id means nothing here).
        var containers = new ContainerRegistry();
        return new AppHost(new FileDiagSink(paths.Logs), new VelopackUpdater(), TimeProvider.System, dev,
            new SessionDirectory(SessionDirectory.Default, containers), new TcpTelemetryConnector(), new RecordingStore(paths.Recordings), paths.Recordings,
            new SettingsStore(paths.Settings), new UnityWorkspace(), new ProcessHost(), new WindowArranger(), new PlayRecords(), containers,
            SessionDirectory.Default, () => PlaytestCleanup.Prune(AppPaths.Playtests));
    }

    public void Start()
    {
        Log.AppStarted(Version, DevCopy);
        Updates.Start();
        if (_prunePlaytests is not null)
            _pruning = Time.CreateTimer(_ => PrunePlaytests(), null, TimeSpan.Zero, PruneEvery);
    }

    public void Dispose()
    {
        _pruning?.Dispose();
        Monitor.Dispose();
        Updates.OnQuit();
        Updates.Dispose();
        Log.AppStopped();
        (Sink as IDisposable)?.Dispose();
    }
}
