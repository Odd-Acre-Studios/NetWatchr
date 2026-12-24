using System.Globalization;

namespace NetWatchr.Core.Games;

/// <summary>A file another process is writing, read as it grows (the player's log).</summary>
public interface ILogFollower
{
    /// <summary>When the file was last written, or null if it doesn't exist (yet).</summary>
    DateTimeOffset? LastWriteUtc { get; }

    /// <summary>The whole lines written since the last read (a partial last line waits for the next).</summary>
    IReadOnlyList<string> ReadNew();

    /// <summary>Whatever is left, the partial last line included.</summary>
    IReadOnlyList<string> ReadRest();
}

/// <summary>A saved session being written: its gameplay lines, then the logs copied beside it.</summary>
public interface IPlayRecord : IDisposable
{
    string Path { get; }

    void Write(string line);

    /// <summary>Writes the closing line and copies the player log (and a background server's log) beside the session.</summary>
    void Close(string closingLine, string playerLog, string? serverLog);
}

/// <summary>Where single-player sessions are kept, and what a session needs to know about the repository.</summary>
public interface IPlayRecords
{
    /// <summary>Where the player writes its log when nothing else is said (Unity's own place for this game).</summary>
    string PlayerLog(GameProject game);

    ILogFollower Follow(string path);

    /// <summary>Deletes the oldest sessions past the limit, then starts this one in its own folder (<see cref="PlayRules.SessionFolder"/>).</summary>
    IPlayRecord Begin(GameProject game, string stamp, string header);

    /// <summary>The repository's name, its commit, and whether it has uncommitted changes.</summary>
    (string Name, string Commit, bool Dirty) Repository(GameProject game);
}

/// <summary>One line shown while a session runs: a gameplay event, or something that looks like a problem.</summary>
public sealed record PlayLine(string Text, bool Problem);

/// <summary>How a session ended.</summary>
public sealed record PlayResult(int ProcessId, string PlayerLog, string? SessionPath, int? ExitCode);

/// <summary>
/// A single-player session (the template's play.ps1, in C#): start the player, show its gameplay lines and errors as
/// they happen, and save them with its full log when it closes. Headless or not waiting, it only starts the player.
/// </summary>
public sealed class PlaySession(IProcessHost host, IPlayRecords records, TimeProvider time)
{
    /// <param name="processStarted">Called once the game's process has started (the app shows the Sessions page then, and can stop it).</param>
    public async Task<PlayResult> RunAsync(GameProject game, PlayPlan plan, bool wait, IProgress<PlayLine>? shown, CancellationToken cancellationToken,
        Action<IGameProcess>? processStarted = null)
    {
        if (game.Networked && game.Engine == GameEngine.Unity)
            host.WriteText(LaunchRules.SimulatorProfilePath(game), LaunchRules.SimulatorProfile);
        DateTimeOffset started = time.GetUtcNow();
        string stamp = PlayRules.Stamp(started);
        // A watched session's folder goes to the game (-session) so it saves its own files there (screenshots), and
        // its log is written there (-logFile) rather than in Unity's own place.
        string? sessionFolder = plan.Headless || !wait ? null : PlayRules.SessionFolder(game, stamp);
        string playerLog = plan.Headless ? PlayRules.HeadlessLog(game)
            : sessionFolder is not null ? Path.Combine(sessionFolder, PlayRules.PlayerLogName) : records.PlayerLog(game);
        var spec = new ProcessSpec("player", PlayRules.Executable(game, plan.Backend), PlayRules.BuildFolder(game, plan.Backend),
            PlayRules.Arguments(game, plan, playerLog, sessionFolder), playerLog, Windowed: !plan.Headless);
        using IGameProcess process = host.Start(spec);
        processStarted?.Invoke(process);
        if (plan.Headless || !wait)
            return new PlayResult(process.Id, playerLog, null, null);

        (string name, string commit, bool dirty) = records.Repository(game);
        using IPlayRecord record = records.Begin(game, stamp, PlayRules.Header(game, started, name, commit, dirty, plan.Backend));
        ILogFollower log = records.Follow(playerLog);
        // Unity replaces the old log when the game starts: wait for the new one before reading.
        while (!process.HasExited && !(log.LastWriteUtc is { } written && written >= started.AddSeconds(-1)))
            await Task.Delay(TimeSpan.FromMilliseconds(200), time, cancellationToken).ConfigureAwait(true);
        while (!process.HasExited)
        {
            Show(game, log.ReadNew(), record, shown);
            await Task.Delay(TimeSpan.FromMilliseconds(250), time, cancellationToken).ConfigureAwait(true);
        }
        await Task.Delay(TimeSpan.FromMilliseconds(300), time, cancellationToken).ConfigureAwait(true);
        Show(game, log.ReadRest(), record, shown);

        // A networked game's single player runs its own server in the background, which logs beside the player log.
        string serverLog = Path.Combine(Path.GetDirectoryName(playerLog) ?? "", "server.log");
        ILogFollower server = records.Follow(serverLog);
        string? keptServerLog = server.LastWriteUtc is { } serverWritten && serverWritten >= started ? serverLog : null;
        record.Close("# The game closed (exit " + (process.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "?") + ") at "
            + time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC.", playerLog, keptServerLog);
        return new PlayResult(process.Id, playerLog, record.Path, process.ExitCode);
    }

    private static void Show(GameProject game, IReadOnlyList<string> lines, IPlayRecord record, IProgress<PlayLine>? shown)
    {
        foreach (PlayLine line in lines.Select(each => PlayRules.Shown(game, each)).OfType<PlayLine>())
        {
            record.Write(line.Text);
            shown?.Report(line);
        }
    }
}
