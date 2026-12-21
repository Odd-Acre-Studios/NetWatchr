using Avalonia;
using NetWatchr.Platform;
using Velopack;

namespace NetWatchr.App;

internal static class Program
{
    /// <summary>The running instance's guard, listened on by <see cref="App"/>.</summary>
    public static SingleInstance? Instance { get; private set; }

    /// <summary>
    /// Only the Velopack-installed copy uses the real data. Every run from the repo (Debug or Release,
    /// <c>artifacts/publish</c>) is a dev copy: its own data folder (<see cref="AppPaths"/>) and
    /// single-instance names, so it runs next to the installed app without touching it.
    /// </summary>
    public static bool IsDevCopy { get; private set; } = true;

    // Nothing that needs Avalonia or a SynchronizationContext before StartWithClassicDesktopLifetime.
    [STAThread]
    public static void Main(string[] args)
    {
        // First, exactly once: Velopack's install/update/uninstall hooks run here and exit.
        VelopackApp.Build().Run();

        IsDevCopy = !VelopackUpdater.IsRunningInstalled();

        // One NetWatchr at a time (installed and dev each): a second launch shows the running window instead.
        Instance = SingleInstance.ForThisBuild(debug: IsDevCopy);
        if (!Instance.TryAcquire())
        {
            Instance.SignalActivate();
            Instance.Dispose();
            return;
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance?.Dispose();
        }
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
#if DEBUG
            .WithDeveloperTools()
#endif
            .LogToTrace();
}
