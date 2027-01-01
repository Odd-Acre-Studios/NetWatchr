using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NetWatchr.App.Services;
using NetWatchr.App.ViewModels;
using NetWatchr.App.Views;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Updates;

namespace NetWatchr.App.Tests;

/// <summary>The real App (styles) on Avalonia's headless platform with Skia drawing.</summary>
public static class TestApp
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>Runs a test body on the headless UI thread (what [AvaloniaFact] would do).</summary>
    public static Task Run(Action test) => Session.Value.Dispatch(test, TestContext.Current.CancellationToken);
}

/// <summary>
/// The main window and its view model on a host built from fakes (memory log, scripted updater, fake
/// clock), driven like a user would (RingView's pattern; Avalonia.Headless.XUnit is not used).
/// </summary>
internal sealed class UiHarness : IDisposable
{
    private UiHarness(AppHost host, FakeUpdater updater, MemorySink sink, FakeTimeProvider time, MainWindowViewModel vm, MainWindow window)
    {
        Host = host;
        Updater = updater;
        Sink = sink;
        Time = time;
        ViewModel = vm;
        Window = window;
    }

    public AppHost Host { get; }
    public FakeGames Games { get; private init; } = null!;
    public MemorySettings Settings { get; private init; } = null!;
    public FakeBuilds Builds { get; private init; } = null!;
    public FakePlays Plays { get; private init; } = null!;
    public FakeUpdater Updater { get; }
    public MemorySink Sink { get; }
    public FakeTimeProvider Time { get; }
    public MainWindowViewModel ViewModel { get; }
    public MainWindow Window { get; }

    public string LogText => string.Join("\n", Sink.Lines);

    public static UiHarness Start(bool installed = false, MemorySettings? saved = null)
    {
        MemorySettings settings = saved ?? new MemorySettings();
        var updater = new FakeUpdater { IsInstalled = installed };
        var sink = new MemorySink();
        var time = new FakeTimeProvider();
        var games = new FakeGames();
        var builds = new FakeBuilds();
        var plays = new FakePlays();
        var host = new AppHost(sink, updater, time, devCopy: !installed, games, games, recordings: null, recordingsFolder: null, settings, builds, games, games, plays);
        var vm = new MainWindowViewModel(host);
        var window = new MainWindow { DataContext = vm, Host = host };
        window.Show();
        host.Start();
        var harness = new UiHarness(host, updater, sink, time, vm, window) { Games = games, Settings = settings, Builds = builds, Plays = plays };
        harness.Settle();
        return harness;
    }

    /// <summary>What the window's timer does: a second of ticks (the clock moves with them), then settles.</summary>
    public void Run(TimeSpan span)
    {
        int ticks = (int)(span.TotalMilliseconds / 100);
        for (int i = 0; i < ticks; i++)
        {
            Time.Advance(TimeSpan.FromMilliseconds(100));
            ViewModel.Tick();
            // What the clock let continue runs now, as the app's dispatcher runs it between timer ticks.
            Dispatcher.UIThread.RunJobs();
        }
        Settle();
    }

    /// <summary>Lets layout and pending work settle for a while.</summary>
    public void Settle(int ms = 100)
    {
        DateTime until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A real left click on a control, as the mouse does it (press and release at its center), then settles.</summary>
    public void Click(Control control) => Click(control, Avalonia.Input.MouseButton.Left);

    public void RightClick(Control control) => Click(control, Avalonia.Input.MouseButton.Right);

    /// <summary>Chooses from a drop-down as the mouse does: opens it, then clicks the choice.</summary>
    public void Choose(ComboBox box, object choice)
    {
        Click(box);
        ClickInPopup(box.ContainerFromItem(choice) ?? throw new InvalidOperationException("No choice " + choice));
    }

    /// <summary>A left click on something in an open menu or drop-down, which may be a window of its own.</summary>
    public void ClickInPopup(Control control)
    {
        TopLevel top = TopLevel.GetTopLevel(control) ?? throw new InvalidOperationException("Not open");
        Point at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top)
            ?? throw new InvalidOperationException("Not open");
        top.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
        top.MouseDown(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        top.MouseUp(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Settle();
    }

    private void Click(Control control, Avalonia.Input.MouseButton button)
    {
        Point at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)
            ?? throw new InvalidOperationException("Not in the window");
        Window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
        Window.MouseDown(at, button, Avalonia.Input.RawInputModifiers.None);
        Window.MouseUp(at, button, Avalonia.Input.RawInputModifiers.None);
        Settle();
    }

    /// <summary>
    /// A real drag with the left button, as the mouse does it: pressed at one control's center, moved in steps to
    /// another's, released there; then settles.
    /// </summary>
    public void Drag(Control from, Control to)
    {
        Point start = Center(from);
        Point end = Center(to);
        Window.MouseMove(start, Avalonia.Input.RawInputModifiers.None);
        Window.MouseDown(start, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        for (int step = 1; step <= 10; step++)
        {
            Point at = start + (end - start) * (step / 10.0);
            Window.MouseMove(at, Avalonia.Input.RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
        }
        Window.MouseUp(end, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Settle();
    }

    private Point Center(Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)
        ?? throw new InvalidOperationException("Not in the window");

    public T Named<T>(string name) where T : Control =>
        Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException("Not found: " + name);

    public void Dispose()
    {
        Window.Close();
        Host.Dispose();
    }
}

/// <summary>Single-player sessions in memory: a player log that says the game started, and what was saved.</summary>
internal sealed class FakePlays : NetWatchr.Core.Games.IPlayRecords
{
    public List<string> Saved { get; } = [];

    public string PlayerLog(NetWatchr.Core.Games.GameProject game) => "Player.log";

    public NetWatchr.Core.Games.ILogFollower Follow(string path) => new Log();

    public NetWatchr.Core.Games.IPlayRecord Begin(NetWatchr.Core.Games.GameProject game, string stamp, string header) => new Record(this, stamp);

    public (string Name, string Commit, bool Dirty) Repository(NetWatchr.Core.Games.GameProject game) => ("test-game", "abc1234", false);

    private sealed class Log : NetWatchr.Core.Games.ILogFollower
    {
        private bool _read;

        public DateTimeOffset? LastWriteUtc => DateTimeOffset.MaxValue;

        public IReadOnlyList<string> ReadNew()
        {
            if (_read)
                return [];
            _read = true;
            return ["[play] 1.2 session.started seed=7"];
        }

        public IReadOnlyList<string> ReadRest() => ReadNew();
    }

    private sealed class Record(FakePlays plays, string stamp) : NetWatchr.Core.Games.IPlayRecord
    {
        public string Path => stamp + ".log";

        public void Write(string line) => plays.Saved.Add(line);

        public void Close(string closingLine, string playerLog, string? serverLog) => plays.Saved.Add(closingLine);

        public void Dispose()
        {
        }
    }
}

/// <summary>Settings kept in memory, counting saves.</summary>
internal sealed class MemorySettings : NetWatchr.Core.Settings.ISettingsStore
{
    public NetWatchr.Core.Settings.AppSettings Stored { get; set; } = NetWatchr.Core.Settings.AppSettings.Default;

    public int Saves { get; private set; }

    public NetWatchr.Core.Settings.SettingsProblem? Problem { get; init; }

    public NetWatchr.Core.Settings.AppSettings Load() => Stored;

    public bool Save(NetWatchr.Core.Settings.AppSettings settings)
    {
        Stored = settings;
        Saves++;
        return true;
    }
}

internal sealed class MemorySink : IDiagSink
{
    public List<string> Lines { get; } = [];

    public void Write(DiagLevel level, string scope, string message) => Lines.Add(scope + ": " + message);
}

/// <summary>An update feed the test scripts: what a check finds, and what applying did.</summary>
internal sealed class FakeUpdater : IUpdater
{
    public bool IsInstalled { get; set; }

    public string? Offered { get; set; }

    public List<string> Applied { get; } = [];

    public Task<string?> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(Offered);

    public Task DownloadAsync(Action<int> progress, CancellationToken cancellationToken)
    {
        progress(100);
        return Task.CompletedTask;
    }

    public void ApplyAndRestart() => Applied.Add("restart");

    public void ApplyOnExit() => Applied.Add("on exit");
}
