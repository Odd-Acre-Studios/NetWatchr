using System.Diagnostics;
using System.Globalization;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Platform;

/// <summary>
/// The folder game processes register in (a game's Telemetry assembly): one <c>&lt;pid&gt;.json</c> per running process,
/// deleted when it stops. A file whose process has gone (a crash) is skipped, never deleted: it's the game's; so is one
/// whose id some other program has now. A server
/// in a container registers as <c>&lt;container&gt;.json</c>: it's read as the <c>docker run</c> NetWatchr started it with
/// (<paramref name="containers"/>), and skipped if NetWatchr didn't start it.
/// </summary>
public sealed class SessionDirectory(string folder, ContainerRegistry? containers = null) : ISessionDirectory
{
    /// <summary><c>%LOCALAPPDATA%\OddAcre\Telemetry\Sessions</c>, where every Odd Acre game registers by default.</summary>
    public static string Default =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OddAcre", "Telemetry", "Sessions");

    /// <summary>How far a process's start time and the time its game writes may disagree.</summary>
    private static readonly TimeSpan ClockSlack = TimeSpan.FromSeconds(2);

    public string Folder { get; } = folder;

    public IReadOnlyList<SessionRegistration> Scan()
    {
        if (!Directory.Exists(Folder))
            return [];
        var found = new List<SessionRegistration>();
        foreach (string file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            SessionRegistration? registration;
            try
            {
                registration = SessionRegistration.Parse(File.ReadAllText(file));
            }
            catch (IOException)
            {
                continue; // being written or deleted right now; the next scan sees it
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            if (registration?.Container is { } container)
                registration = containers is not null && containers.TryGetProcess(container, out int runner) ? registration with { ProcessId = runner } : null;
            if (registration is not null && IsRunning(registration.ProcessId, registration.Container is null ? registration.StartedUtc : default))
                found.Add(registration);
        }
        return found;
    }

    public bool IsRegistered(SessionRegistration registration)
    {
        string file = Path.Combine(Folder, (registration.Container ?? registration.ProcessId.ToString(CultureInfo.InvariantCulture)) + ".json");
        try
        {
            return File.Exists(file) && (SessionRegistration.Parse(File.ReadAllText(file)) is not { } there || there.StartedUtc == registration.StartedUtc);
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true; // being written or deleted right now
        }
    }

    public bool IsAlive(int processId) => IsRunning(processId, default);

    /// <summary>Whether the process runs and, if the game said when it started, already did then: a later one only got its id.</summary>
    private static bool IsRunning(int processId, DateTimeOffset registered)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return !process.HasExited && (registered == default || process.StartTime.ToUniversalTime() <= registered + ClockSlack);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Not ours to inspect: Windows gave a stale registration's process id (a game killed before it
            // unregistered) to a protected process. A game NetWatchr watches runs as the user, so it isn't one
            // (2026-12-16: this threw out of the scan and took the app down).
            return false;
        }
    }
}
