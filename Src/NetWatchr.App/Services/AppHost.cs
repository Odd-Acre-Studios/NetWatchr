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
        IBuildWorkspace workspace, IProcessHost processes, IWindowArranger windows, IPlayRecords plays)
    {
        _settingsStore = settings;
        Settings = settings.Load();
        Sink = sink;
        DevCopy = devCopy;
        Time = time;
        RecordingsFolder = recordingsFolder;
        Log = new DiagLog(sink, new LogRedactor());
        Updates = new UpdateService(updater, time, Log);
        Monitor = new SessionMonitor(sessions, connector, recordings, time, Log);
        Builder = new GameBuilder(workspace, time, Log);
        Launcher = new Launcher(processes, windows, Monitor, time, Log);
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

    public IDiagSink Sink { get; }

    /// <summary>What NetWatchr remembers between runs (window placement, pane sizes).</summary>
    public AppSettings Settings { get; private set; }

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
        return new AppHost(new FileDiagSink(paths.Logs), new VelopackUpdater(), TimeProvider.System, dev,
            new SessionDirectory(SessionDirectory.Default), new TcpTelemetryConnector(), new RecordingStore(paths.Recordings), paths.Recordings,
            new SettingsStore(paths.Settings), new UnityWorkspace(), new ProcessHost(), new WindowArranger(), new PlayRecords());
    }

    public void Start()
    {
        Log.AppStarted(Version, DevCopy);
        Updates.Start();
    }

    public void Dispose()
    {
        Monitor.Dispose();
        Updates.OnQuit();
        Updates.Dispose();
        Log.AppStopped();
        (Sink as IDisposable)?.Dispose();
    }
}
