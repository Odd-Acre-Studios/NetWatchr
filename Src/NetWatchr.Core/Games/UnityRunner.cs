using System.Globalization;
using System.Text.RegularExpressions;
using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Core.Games;

/// <summary>How the last run of Unity's editor ended, how many runs it had, and the logs kept aside because something went wrong in them.</summary>
public sealed record UnityEnd(int ExitCode, int Runs, bool OutOfMemory, bool OverLimit, string Log, IReadOnlyList<string> KeptLogs)
{
    /// <summary>Another Unity has the project, so this one couldn't.</summary>
    public bool ProjectInUse { get; init; }
}

/// <summary>A crash of one of Unity's own tools that comes and goes: the same run usually passes the next time.</summary>
/// <param name="Lines">What its log says: only what a crash writes, never a mistake in the project's code or data.</param>
/// <param name="ExitCodes">What it ends the editor with.</param>
/// <param name="ClearCache">A folder of the project to clear before the next try.</param>
public sealed record UnityCrash(string Name, Regex? Lines, IReadOnlyList<int> ExitCodes, string? ClearCache);

/// <summary>
/// Runs Unity's editor for a build or for tests, and puts up with its faults in one way for every game. One that finished but doesn't exit is
/// stopped and its result stands. One whose own tools crashed runs again, up to twice. One that takes all the memory it may have doesn't.
/// The files that Unity rewrites in every batch run are put back.
/// </summary>
public sealed partial class UnityRunner(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    public const int MostRuns = 3;

    /// <summary>What a run that was stopped for taking too long ends with, as the timeout command does.</summary>
    public const int OverLimit = 124;

    /// <summary>On a build server nobody is there to see that one hangs.</summary>
    public static readonly TimeSpan MostOnBuildServer = TimeSpan.FromMinutes(30);

    public const string InUse = "The project is open in another Unity. Close it first.";

    public const string CrashFolder = "unity-crashes";
    public const string MemoryFolder = "memory-stops";

    /// <summary>How often the log is read while the editor runs.</summary>
    public static readonly TimeSpan LogCheckEvery = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the editor gets to exit once its log says the build succeeded (2026-12-16: the Linux server built in 19 s, then the
    /// editor never exited and Start waited 10 minutes).
    /// </summary>
    public static readonly TimeSpan BuildGrace = TimeSpan.FromSeconds(60);

    /// <summary>After tests only a moment: the results are written before that line, and Unity then waited up to 93 s for its own helpers.</summary>
    public static readonly TimeSpan TestGrace = TimeSpan.FromSeconds(5);

    /// <summary>How long Windows gets to finish stopping the editor. One stopped while it draws can stay behind (2026-12-27).</summary>
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(10);

    public static IReadOnlyList<UnityCrash> Crashes { get; } =
    [
        // An access violation in its cache builder (IN-163542). Never seen with the cache cleared.
        new("the Burst compiler", BurstCrash(), [], "Library/BurstCache"),
        // Unity.ILPP.Runner, which rewrites compiled assemblies, dies. What it reports about a game's code is an ordinary error.
        new("code processing (ILPP)", CodeProcessingCrash(), [], null),
        // Any .NET program that Unity starts, the C# compiler too: what .NET itself writes when it dies.
        new("a .NET tool", DotnetCrash(), [], null),
        // An access violation (0xC0000005), or .NET ending the editor (0x80131623).
        new("the editor", null, [-1073741819, -2146232797], null),
    ];

    /// <summary>What Unity rewrites in a batch run though nobody changed it: an emptied list without a graphics card, a preloaded asset's id in a build.</summary>
    private static readonly string[] Rewritten =
        [Path.Combine("ProjectSettings", "ProjectSettings.asset"), Path.Combine("Assets", "Settings", "UniversalRenderPipelineGlobalSettings.asset"),
            Path.Combine("Assets", "UniversalRenderPipelineGlobalSettings.asset")];

    /// <summary>The build script's own last line, <c>Build succeeded: ...</c>, if there is one.</summary>
    public static string? Succeeded(string text) => SucceededLine().Matches(text) is { Count: > 0 } lines ? lines[^1].Value.TrimEnd('\r') : null;

    /// <summary>A licensed editor logs this early; without it a failure is nearly always the license.</summary>
    public static bool Licensed(string text) => text.Contains("Successfully resolved entitlement details", StringComparison.Ordinal);

    /// <summary>The crashes that a run's log or exit code shows.</summary>
    public static IReadOnlyList<UnityCrash> Crashed(string text, int exitCode) =>
        Crashes.Where(each => each.ExitCodes.Contains(exitCode) || each.Lines?.IsMatch(text) == true).ToList();

    /// <param name="what">What it is for, in progress messages: "Building Example (development)".</param>
    /// <param name="target">The build target in the arguments, whose Library this needs.</param>
    /// <param name="output">A file that only this run may have written, removed before each run.</param>
    public async Task<UnityEnd> RunAsync(GameProject game, string what, string kind, string editor, IReadOnlyList<string> arguments, string target, string logPath, string? output,
        IProgress<string>? progress, CancellationToken cancellationToken)
    {
        TimeSpan? most = workspace.IsBuildServer ? MostOnBuildServer : null;
        if (workspace.IsBuildServer && !IsOpen())
            UnityLibrary.Switch(workspace, game.Folder, target, progress);
        Dictionary<string, byte[]> before = Rewritten.Select(each => Path.Combine(game.Folder, each))
            .Select(path => (path, bytes: workspace.ReadBytes(path))).Where(each => each.bytes is not null).ToDictionary(each => each.path, each => each.bytes!, StringComparer.Ordinal);
        List<string> kept = [];
        for (int run = 1; ; run++)
        {
            // Or an old log's last lines, or an old run's results, would be taken for this one's.
            // Unity itself only exits with 1 then, and its log says nothing about it. It holds this file open for as long as it has the project.
            if (IsOpen() || !workspace.DeleteFile(logPath) || (output is not null && !workspace.DeleteFile(output)))
                return new UnityEnd(1, run, false, false, "", kept) { ProjectInUse = true };
            progress?.Report(F($"{what} with Unity {game.EngineVersion}, run {run}..."));
            log.BuildStarted(game.Product, kind, run);
            Ended ended;
            try
            {
                ended = await WatchedAsync(editor, arguments, logPath, most, cancellationToken).ConfigureAwait(true);
            }
            finally
            {
                PutBack(before, progress);
            }
            string text = workspace.ReadText(logPath) ?? "";
            if (ended.Run.LargestProcess > 0)
                progress?.Report(F($"Unity took {ended.Run.LargestProcess / EditorLimits.Gigabyte:0.0} GB of memory at most."));
            Say(game, kind, ended, most, text, progress);

            IReadOnlyList<UnityCrash> crashes = Crashed(text, ended.Run.ExitCode);
            string names = string.Join(", ", crashes.Select(each => each.Name));
            if (crashes.Count > 0)
            {
                kept.Add(Keep(game, logPath, CrashFolder));
                progress?.Report("Crashed in this run: " + names + ". Its log is kept: " + kept[^1]);
            }
            bool outOfMemory = EditorLimits.Reached(ended.Run);
            if (outOfMemory)
            {
                // Not run again: whatever grew would only do it twice. The log has where Unity was when it was refused more.
                log.EditorOutOfMemory(game.Product, kind, EditorLimits.ProcessMemory / EditorLimits.Gigabyte);
                kept.Add(Keep(game, logPath, MemoryFolder));
            }
            // Errors in the game's code are real, whatever else crashed.
            bool again = ended.Run.ExitCode != 0 && crashes.Count > 0 && !outOfMemory && ended.Why != Stop.OverLimit && !CompileError().IsMatch(text) && run < MostRuns;
            if (!again)
            {
                return new UnityEnd(ended.Run.ExitCode, run, outOfMemory, ended.Why == Stop.OverLimit, text, kept)
                    { ProjectInUse = text.Contains("another Unity instance is running with this project open", StringComparison.Ordinal) };
            }
            foreach (string cache in crashes.Select(each => each.ClearCache).OfType<string>())
                workspace.DeleteFolder(Path.Combine([game.Folder, .. cache.Split('/')]));
            progress?.Report("Unity's own tools crashed (" + names + "), not the game; running Unity again.");
        }

        bool IsOpen() => workspace.IsInUse(Path.Combine(game.Folder, "Temp", "UnityLockfile"));
    }

    private enum Stop
    {
        None,
        Done,
        OverLimit,
    }

    /// <param name="Gone">False when Windows hasn't finished stopping the editor.</param>
    private sealed record Ended(CompileRun Run, Stop Why, bool Gone);

    /// <summary>Runs the editor and reads its log meanwhile, for the line that says its work is done.</summary>
    private async Task<Ended> WatchedAsync(string editor, IReadOnlyList<string> arguments, string logPath, TimeSpan? most, CancellationToken cancellationToken)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        DateTimeOffset began = time.GetUtcNow();
        Task<CompileRun> running = workspace.RunEditorAsync(editor, arguments, null, stop.Token);
        DateTimeOffset? doneAt = null;
        (int ExitCode, TimeSpan Grace) done = default;
        while (!running.IsCompleted)
        {
            await Task.WhenAny(running, Task.Delay(LogCheckEvery, time, cancellationToken)).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            if (running.IsCompleted)
                break;
            if (doneAt is null && Done(workspace.ReadText(logPath) ?? "") is { } said)
            {
                doneAt = time.GetUtcNow();
                done = said;
            }
            Stop why = doneAt is { } at ? time.GetUtcNow() - at >= done.Grace ? Stop.Done : Stop.None
                : most is { } limit && time.GetUtcNow() - began >= limit ? Stop.OverLimit : Stop.None;
            if (why == Stop.None)
                continue;
            stop.Cancel();
            bool gone = await Task.WhenAny(running, Task.Delay(StopWait, time, cancellationToken)).ConfigureAwait(true) == running;
            return new Ended(new CompileRun(why == Stop.Done ? done.ExitCode : OverLimit, why == Stop.OverLimit, 0), why, gone);
        }
        return new Ended(await running.ConfigureAwait(true), Stop.None, true);
    }

    private static (int ExitCode, TimeSpan Grace)? Done(string text) =>
        TestsDone().Match(text) is { Success: true } tests ? (int.Parse(tests.Groups[1].Value, CultureInfo.InvariantCulture), TestGrace)
            : Succeeded(text) is not null ? (0, BuildGrace) : null;

    private void Say(GameProject game, string kind, Ended ended, TimeSpan? most, string text, IProgress<string>? progress)
    {
        if (ended.Why == Stop.OverLimit)
            progress?.Report(F($"Unity took longer than its limit of {most!.Value.TotalMinutes:0} minutes; stopped it. This run failed."));
        else if (ended.Why == Stop.Done && TestsDone().IsMatch(text))
            progress?.Report("Unity finished its tests but was slow to exit; stopped it. The results stand.");
        else if (ended.Why == Stop.Done)
        {
            log.BuildStopped(game.Product, kind, BuildGrace);
            progress?.Report(F($"Unity built it but didn't exit within {BuildGrace.TotalSeconds:0} s; stopped it. The build stands."));
        }
        if (!ended.Gone)
            progress?.Report("Windows hasn't finished stopping Unity. The project may stay locked until it has.");
    }

    private void PutBack(Dictionary<string, byte[]> before, IProgress<string>? progress)
    {
        foreach ((string path, byte[] bytes) in before)
        {
            if (workspace.ReadBytes(path) is not { } now || !now.AsSpan().SequenceEqual(bytes))
            {
                workspace.WriteBytes(path, bytes);
                progress?.Report("Put " + Path.GetFileName(path) + " back as it was: Unity had changed it.");
            }
        }
    }

    private string Keep(GameProject game, string logPath, string folder)
    {
        string copy = Path.Combine(game.LogsFolder, folder,
            time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "Z-" + Path.GetFileName(logPath));
        if (workspace.ReadText(logPath) is not null)
            workspace.CopyFile(logPath, copy);
        return copy;
    }

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"Burst compiler failed|Burst compiler \(.*\) failed|Unexpected error in Burst compilation|Burst error BC\d+: Unexpected internal compiler error|Burst error BC0101: Unexpected error while processing function")]
    private static partial Regex BurstCrash();

    [GeneratedRegex(@"^Unhandled exception\. Grpc\.Core\.RpcException: Status\(StatusCode=""(Unavailable|Internal)""", RegexOptions.Multiline)]
    private static partial Regex CodeProcessingCrash();

    [GeneratedRegex(@"^Fatal error\.\s*$|^Fatal error\. (System\.AccessViolationException|Internal CLR error)|^\s*Internal CLR error", RegexOptions.Multiline)]
    private static partial Regex DotnetCrash();

    [GeneratedRegex(@"^Test run completed\. Exiting with code (\d+)", RegexOptions.Multiline)]
    private static partial Regex TestsDone();

    [GeneratedRegex(@": error CS\d+")]
    private static partial Regex CompileError();

    [GeneratedRegex(@"^Build succeeded: .*$", RegexOptions.Multiline)]
    private static partial Regex SucceededLine();
}
