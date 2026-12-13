using System.Reflection;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Updates;
using NetWatchr.Platform;

namespace NetWatchr.App.Services;

/// <summary>
/// The app's services, wired once: the log, the updater and its schedule. The real host writes to
/// <c>%APPDATA%\NetWatchr</c> and reads GitHub releases; tests build one on fakes.
/// </summary>
public sealed class AppHost : IDisposable
{
    public AppHost(IDiagSink sink, IUpdater updater, TimeProvider time, bool devCopy)
    {
        Sink = sink;
        DevCopy = devCopy;
        Log = new DiagLog(sink, new LogRedactor());
        Updates = new UpdateService(updater, time, Log);
    }

    /// <summary>The app's version, as Directory.Build.props set it.</summary>
    public static string Version { get; } =
        typeof(AppHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public IDiagSink Sink { get; }

    public DiagLog Log { get; }

    public UpdateService Updates { get; }

    public bool DevCopy { get; }

    public static AppHost CreateReal(bool dev)
    {
        AppPaths paths = AppPaths.ForCurrentUser(dev);
        return new AppHost(new FileDiagSink(paths.Logs), new VelopackUpdater(), TimeProvider.System, dev);
    }

    public void Start()
    {
        Log.AppStarted(Version, DevCopy);
        Updates.Start();
    }

    public void Dispose()
    {
        Updates.OnQuit();
        Updates.Dispose();
        Log.AppStopped();
        (Sink as IDisposable)?.Dispose();
    }
}
