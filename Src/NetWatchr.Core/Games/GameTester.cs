using System.Globalization;
using System.Text.RegularExpressions;
using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Core.Games;

/// <summary>What one of a project's checks said, and whether all was well.</summary>
public sealed record CheckEnd(bool Ok, IReadOnlyList<string> Said);

/// <summary>Unity's two kinds of tests.</summary>
public enum UnityTests
{
    EditMode,
    PlayMode,
}

/// <summary>Which tests to run, and where.</summary>
/// <param name="Only">Only this kind, or both (Unity).</param>
/// <param name="Filter">Only the tests whose full names match, as the engine matches them.</param>
/// <param name="InCi">On a build server: it may have no graphics card, and a run that hangs is stopped.</param>
public sealed record TestPlan(UnityTests? Only = null, string? Filter = null, bool InCi = false)
{
    /// <summary>Everything the game has. Part of it is for working on a few tests.</summary>
    public bool IsWhole => Only is null && Filter is null;
}

/// <summary>How it went, in a sentence, with the logs of each engine run and those kept aside because something went wrong in them.</summary>
public sealed record TestsEnd(bool Succeeded, string Message, IReadOnlyList<string> Logs, IReadOnlyList<string> KeptLogs);

/// <summary>
/// A game's checks, then its tests: plain .NET ones first, since they take seconds, then the engine's, without a window. It stops at the first part that
/// fails. An engine's exit code isn't trusted alone: its own report has to say that tests ran and that none failed.
/// </summary>
public sealed partial class GameTester(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    /// <summary>How long one engine run may take on a build server. By hand there is no limit: whoever waits can stop it.</summary>
    public static readonly TimeSpan MostInCi = TimeSpan.FromMinutes(30);

    private const int ErrorsShown = 10;
    private const int LinesShown = 60;

    private readonly List<string> _logs = [];
    private readonly List<string> _kept = [];
    private int _passed;

    public static string ResultsPath(GameProject game, UnityTests kind) => Path.Combine(game.Folder, "TestResults", kind + ".xml");

    /// <summary>Unreal writes its report, and here also its log, into a folder of its own.</summary>
    public static string ReportFolder(GameProject game) => Path.Combine(game.Folder, "TestResults", "unit");

    /// <summary>
    /// Play Mode draws, into nothing anyone sees, so that tests of the interface and of pictures run: batch mode never opens a window.
    /// A build server runs as a service, which may have no graphics card.
    /// </summary>
    public static bool Draws(UnityTests kind, TestPlan plan) => kind == UnityTests.PlayMode && !plan.InCi;

    public static IReadOnlyList<string> UnityArguments(GameProject game, UnityTests kind, TestPlan plan, string logPath, bool burst) =>
    [
        // No -quit: with -runTests it would quit before the tests finish.
        "-projectPath", game.Folder, "-batchmode",
        .. Draws(kind, plan) ? Array.Empty<string>() : ["-nographics"],
        .. burst ? Array.Empty<string>() : ["--burst-disable-compilation"],
        // Or the tests run as whatever was built last, a Linux server say.
        "-buildTarget", "Win64",
        "-runTests", "-testPlatform", kind.ToString(), "-testResults", ResultsPath(game, kind),
        .. plan.Filter is { } filter ? new[] { "-testFilter", filter } : [],
        "-logFile", logPath,
    ];

    public static IReadOnlyList<string> UnrealArguments(GameProject game, TestPlan plan, string logPath) =>
    [
        game.ProjectFile, "-ExecCmds=Automation RunTests " + (plan.Filter ?? game.ProjectName) + ";Quit", "-ReportExportPath=" + ReportFolder(game),
        "-unattended", "-nopause", "-nosplash", "-nosound", "-nullrhi", "-abslog=" + logPath,
    ];

    /// <summary>Why this can't be run, or null.</summary>
    public static string? Problem(GameProject game, TestPlan plan) =>
        game.Engine != GameEngine.Unity && plan.Only is not null ? "only Unity has Edit Mode and Play Mode tests."
        : plan.Filter is { } filter && (filter.Length == 0 || filter.Contains('"') || (game.Engine == GameEngine.Unreal && filter.IndexOfAny([';', ',']) >= 0))
            ? "that filter can't be given to the engine: it is empty or has a quote (or, for Unreal, a comma or semicolon) in it."
        : null;

    public async Task<TestsEnd> TestAsync(GameProject game, TestPlan plan, IReadOnlyList<Func<CheckEnd>> checks, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        string? failed = Problem(game, plan) ?? Checked(checks, progress);
        if (failed is null && plan.IsWhole)
            failed = await DotnetAsync(game, progress, cancellationToken).ConfigureAwait(true);
        failed ??= game.Engine == GameEngine.Unreal
            ? await UnrealAsync(game, plan, progress, cancellationToken).ConfigureAwait(true)
            : await UnityAsync(game, plan, progress, cancellationToken).ConfigureAwait(true);
        if (failed is null && _passed == 0)
            failed = plan.Filter is null ? "no test ran, so nothing is proven." : "no test matches \"" + plan.Filter + "\".";
        return new TestsEnd(failed is null, failed ?? F($"Tests: OK ({_passed} passed)."), _logs, _kept);
    }

    private static string? Checked(IReadOnlyList<Func<CheckEnd>> checks, IProgress<string>? progress)
    {
        foreach (Func<CheckEnd> check in checks)
        {
            CheckEnd end = check();
            foreach (string line in end.Said)
                progress?.Report(line);
            if (!end.Ok)
                return "a check failed, so no test was run.";
        }
        return null;
    }

    private async Task<string?> DotnetAsync(GameProject game, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        foreach (string each in game.Manifest.DotnetTests)
        {
            string folder = Path.Combine([game.Folder, .. each.Split('/')]);
            if (!workspace.FolderExists(folder))
                return GameManifest.FileName + " names .NET tests in " + each + ", which doesn't exist.";
            progress?.Report("Testing " + game.Product + " (.NET, " + each + ")...");
            // From inside the folder: what follows "dotnet test" depends on the test runner the project uses.
            (int exitCode, string output) = await workspace.RunForTextAsync("dotnet", ["test"], folder, cancellationToken).ConfigureAwait(true);
            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (string line in exitCode == 0 ? lines.TakeLast(1) : lines.TakeLast(LinesShown))
                progress?.Report(line);
            if (exitCode != 0)
                return F($"the .NET tests in {each} failed (exit {exitCode}).");
        }
        return null;
    }

    private async Task<string?> UnityAsync(GameProject game, TestPlan plan, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (workspace.EditorPath(game.EngineVersion) is not { } editor)
            return "Unity " + game.EngineVersion + " isn't installed (the Unity Hub's editors folder).";
        bool burst = GameBuilder.PlayerHasBurst(game, BuildKind.Development, workspace);
        foreach (UnityTests kind in plan.Only is { } only ? [only] : Enum.GetValues<UnityTests>())
        {
            string results = ResultsPath(game, kind);
            string logPath = Path.Combine(game.LogsFolder, "test-" + kind + ".log");
            _logs.Add(logPath);
            UnityEnd end = await new UnityRunner(workspace, time, log).RunAsync(game, "Testing " + game.Product + " (" + kind + ", " + (Draws(kind, plan) ? "drawing" : "without drawing") + ")",
                kind + " tests", editor, UnityArguments(game, kind, plan, logPath, burst), logPath, results, plan.InCi ? MostInCi : null, progress, cancellationToken).ConfigureAwait(true);
            _kept.AddRange(end.KeptLogs);
            if (end.ProjectInUse)
                return UnityRunner.InUse;
            TestReport? report = workspace.ReadText(results) is { } text ? TestReport.Unity(text) : null;
            if (report is null)
                return NoResults(kind, end, progress);
            Show(kind.ToString(), report, progress);
            if (end.ExitCode != 0 || !report.IsGood)
                return F($"{kind}: {report.Failed} of {report.Total} tests failed (Unity says \"{report.Result}\" and exited with {end.ExitCode}).");
        }
        return null;
    }

    /// <summary>Why Unity wrote no results, from its log.</summary>
    private static string NoResults(UnityTests kind, UnityEnd end, IProgress<string>? progress)
    {
        string why;
        if (end.OverLimit)
            why = "it took too long and was stopped.";
        else if (end.OutOfMemory)
            why = F($"it had taken the {EditorLimits.ProcessMemory / EditorLimits.Gigabyte:0} GB of memory it may have. Its log is kept: {end.KeptLogs[^1]}");
        else
        {
            List<string> errors = CompileErrors().Matches(end.Log).Select(each => each.Value.Trim()).Distinct(StringComparer.Ordinal).Take(ErrorsShown).ToList();
            foreach (string line in errors.Count > 0 ? errors : end.Log.Split('\n').TakeLast(LinesShown).Select(each => each.TrimEnd('\r')))
                progress?.Report(line);
            why = errors.Count > 0 ? "the game doesn't compile."
                : !UnityRunner.Licensed(end.Log) ? "no Unity license was found for this Windows account." : "see the end of its log above.";
        }
        return F($"Unity wrote no {kind} results (exit {end.ExitCode}): {why}");
    }

    private async Task<string?> UnrealAsync(GameProject game, TestPlan plan, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        BuildResult built = await new UnrealBuilder(workspace, time, log).BuildAsync(game, BuildKind.Development, progress, cancellationToken).ConfigureAwait(true);
        _logs.Add(built.LogPath);
        if (!built.Succeeded)
            return "the game didn't build, so no test was run. " + built.Message;

        string folder = ReportFolder(game);
        string logPath = Path.Combine(folder, "tests.log");
        workspace.DeleteFolder(folder);
        _logs.Add(logPath);
        progress?.Report("Testing " + game.Product + " with Unreal " + game.EngineVersion + "...");
        using CancellationTokenSource limit = new(plan.InCi ? MostInCi : Timeout.InfiniteTimeSpan, time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        CompileRun ended;
        try
        {
            ended = await workspace.RunEditorAsync(Path.Combine(game.EngineBinaries, "UnrealEditor-Cmd.exe"), UnrealArguments(game, plan, logPath), either.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return F($"the tests took over {MostInCi.TotalMinutes:0} minutes and were stopped.");
        }
        if (EditorLimits.Reached(ended))
            return F($"the editor had taken the {EditorLimits.ProcessMemory / EditorLimits.Gigabyte:0} GB of memory it may have.");
        if (workspace.ReadText(Path.Combine(folder, "index.json")) is not { } text || TestReport.Unreal(text) is not { } report)
        {
            // Not tried again: a crash in a test is as likely the game's as the editor's.
            string said = workspace.ReadText(logPath) ?? "";
            if (said.Contains("No automation tests matched", StringComparison.Ordinal))
                return null;
            string? during = TestStarted().Matches(said) is { Count: > 0 } started ? started[^1].Groups[1].Value : null;
            foreach (string line in CriticalError().Match(said).Value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                progress?.Report(line);
            return F($"the editor wrote no test report (exit {ended.ExitCode})") + (during is null ? "." : "; the last test it began was " + during + ".") + " Its log: " + logPath;
        }
        Show("Unreal", report, progress);
        return report.IsGood ? null : F($"{report.Failed} of {report.Total} tests failed.");
    }

    private void Show(string kind, TestReport report, IProgress<string>? progress)
    {
        progress?.Report(F($"{kind}: {report.Total} tests, {report.Passed} passed, {report.Failed} failed, {report.Skipped} skipped."));
        foreach (string failure in report.Failures)
            progress?.Report("  " + failure.ReplaceLineEndings("\n").TrimEnd().Replace("\n", Environment.NewLine + "    ", StringComparison.Ordinal));
        _passed += report.Passed;
    }

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^.*: error CS\d+.*$", RegexOptions.Multiline)]
    private static partial Regex CompileErrors();

    [GeneratedRegex(@"Test Started\. Name=\{[^}]*\} Path=\{([^}]*)\}")]
    private static partial Regex TestStarted();

    /// <summary>What Unreal writes when it dies: the reason and the first calls.</summary>
    [GeneratedRegex(@"=== Critical error: ===.*(?:\r?\n.*){0,14}")]
    private static partial Regex CriticalError();
}
