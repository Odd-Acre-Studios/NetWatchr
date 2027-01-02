using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Core.Games;

/// <summary>
/// Builds an Unreal game's modules with the engine its project names (UnrealBuildTool, through the engine's own
/// <c>Build.bat</c>), which the clients run. Its Linux server and what ships are
/// <see cref="UnrealPackager"/>'s. With nothing changed the first takes seconds. It leaves
/// a file beside the modules (<see cref="GameProject.BuildOutput"/>), since the tool rewrites nothing that's current.
/// The compile runs within <see cref="CompileLimits"/>.
/// </summary>
public sealed partial class UnrealBuilder(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    private const int ErrorsShown = 3;

    public static string LogPath(GameProject game) => Path.Combine(game.LogsFolder, "build-Win64-Unreal.log");

    public static IReadOnlyList<string> Arguments(GameProject game, string logPath, int? cores = null) =>
        [game.ProjectName + "Editor", "Win64", "Development", "-Project=" + game.ProjectFile, "-WaitMutex", "-NoHotReloadFromIDE", "-Log=" + logPath, .. Cores(cores)];

    /// <summary>Unreal's tool starts as many compilers as the computer has cores, whatever they may use, unless it is told.</summary>
    internal static IReadOnlyList<string> Cores(int? cores) => cores is { } most ? ["-MaxParallelActions=" + most.ToString(CultureInfo.InvariantCulture)] : [];

    public async Task<BuildResult> BuildAsync(GameProject game, BuildKind kind, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (kind != BuildKind.Development)
            return await new UnrealPackager(workspace, time, log).BuildAsync(game, kind, progress, cancellationToken).ConfigureAwait(true);
        string logPath = LogPath(game);
        string tool = Path.Combine(game.EngineFolder, "Engine", "Build", "BatchFiles", "Build.bat");
        BuildResult result;
        if (game.EngineFolder.Length == 0 || !workspace.FileExists(tool))
            result = Failed(0, "Unreal Engine " + game.EngineVersion + " isn't installed (set UE_ROOT to the folder that holds UE_" + game.EngineVersion + ").");
        else
        {
            progress?.Report("Building " + game.Product + " with Unreal " + game.EngineVersion + "...");
            using IDisposable turn = await BuildTurns.WaitAsync(workspace, time, tool, game.Product, progress, cancellationToken).ConfigureAwait(true);
            CompileEnd end = await CompileLimits.Ours.RunAsync(
                run =>
                {
                    log.BuildStarted(game.Product, kind.ToString(), run);
                    return workspace.CompileAsync(tool, Arguments(game, logPath, workspace.Cores), CompileLimits.Ours, null, cancellationToken);
                },
                () => workspace.ReadText(logPath) ?? "",
                (run, why, again) =>
                {
                    log.CompilerBroke(game.Product, why, Gigabytes(run), again);
                    if (again)
                        progress?.Report(Blame(run, why) + " Trying once more.");
                }).ConfigureAwait(true);
            CompileRun ended = end.Run;
            if (ended.ExitCode == 0)
            {
                workspace.WriteBytes(game.BuildOutput, Encoding.UTF8.GetBytes(time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC\n"));
                result = new BuildResult(true, 0, end.Runs, logPath, "Build succeeded.", []);
            }
            else
            {
                IReadOnlyList<string> errors = Errors(workspace.ReadText(logPath) ?? "");
                result = Failed(end.Runs, (end.Broke is null ? "The build failed (exit " + ended.ExitCode.ToString(CultureInfo.InvariantCulture) + "). " : Blame(ended, end.Broke) + " It was tried twice. ")
                    + (errors.Count > 0 ? string.Join(" | ", errors) : "See the log.")) with { ExitCode = ended.ExitCode };
            }
        }
        log.BuildFinished(game.Product, result.Succeeded, result.Runs, 0);
        progress?.Report(result.Message);
        return result;

        BuildResult Failed(int runs, string message) => new(false, -1, runs, logPath, message, []);
    }

    internal static double Gigabytes(CompileRun run) => run.LargestProcess / (1024.0 * 1024 * 1024);

    internal static string Blame(CompileRun run, string why) => string.Create(CultureInfo.InvariantCulture, $"The compiler {why} (its largest process had {Gigabytes(run):0.0} GB).");

    /// <summary>The first errors of a build log: the compiler's, the linker's, or the tool's own (the editor is open, say).</summary>
    public static IReadOnlyList<string> Errors(string log) =>
        ErrorLine().Matches(log).Select(match => match.Value.Trim()).Distinct(StringComparer.Ordinal).Take(ErrorsShown).ToList();

    [GeneratedRegex(@"^.*(?::\s(?:fatal\s)?error\s\w*\d+|\berror:\s|Unable to build while Live Coding).*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ErrorLine();
}
