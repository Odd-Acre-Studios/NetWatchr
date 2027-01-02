using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Core.Games;

/// <summary>
/// Builds an Unreal game's modules with the engine its project names (UnrealBuildTool, through the engine's own
/// <c>Build.bat</c>), which the clients run, and its Linux server with the game's own script
/// (<see cref="GameProject.ServerBuildScript"/>). With nothing changed the first takes seconds. It leaves
/// a file beside the modules (<see cref="GameProject.BuildOutput"/>), since the tool rewrites nothing that's current.
/// The compile runs within <see cref="CompileLimits"/>. The server's script sets its own, since it prepares content too.
/// </summary>
public sealed partial class UnrealBuilder(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    private const int ErrorsShown = 3;

    public static string LogPath(GameProject game) => Path.Combine(game.LogsFolder, "build-Win64-Unreal.log");

    public static IReadOnlyList<string> Arguments(GameProject game, string logPath) =>
        [game.ProjectName + "Editor", "Win64", "Development", "-Project=" + game.ProjectFile, "-WaitMutex", "-NoHotReloadFromIDE", "-Log=" + logPath];

    public async Task<BuildResult> BuildAsync(GameProject game, BuildKind kind, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (kind == BuildKind.LinuxServer)
            return await BuildServerAsync(game, progress, cancellationToken).ConfigureAwait(true);
        string logPath = LogPath(game);
        string tool = Path.Combine(game.EngineFolder, "Engine", "Build", "BatchFiles", "Build.bat");
        BuildResult result;
        if (kind != BuildKind.Development)
            result = Failed(0, "NetWatchr makes development builds of an Unreal game only: its own release script makes what ships.");
        else if (game.EngineFolder.Length == 0 || !workspace.FileExists(tool))
            result = Failed(0, "Unreal Engine " + game.EngineVersion + " isn't installed (set UE_ROOT to the folder that holds UE_" + game.EngineVersion + ").");
        else
        {
            progress?.Report("Building " + game.Product + " with Unreal " + game.EngineVersion + "...");
            CompileEnd end = await CompileLimits.Ours.RunAsync(
                run =>
                {
                    log.BuildStarted(game.Product, kind.ToString(), run);
                    return workspace.CompileAsync(tool, Arguments(game, logPath), cancellationToken);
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

        static double Gigabytes(CompileRun run) => run.LargestProcess / (1024.0 * 1024 * 1024);

        static string Blame(CompileRun run, string why) => string.Create(CultureInfo.InvariantCulture, $"The compiler {why} (its largest process had {Gigabytes(run):0.0} GB).");
    }

    private async Task<BuildResult> BuildServerAsync(GameProject game, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        string script = game.ServerBuildScript;
        string logPath = Path.Combine(game.Folder, "Saved", "server-build");
        BuildResult result;
        if (!workspace.FileExists(script))
            result = new BuildResult(false, -1, 0, logPath, "The game has no script that builds its Linux server (" + script + ").", []);
        else
        {
            progress?.Report("Building " + game.Product + "'s Linux server...");
            log.BuildStarted(game.Product, BuildKind.LinuxServer.ToString(), 1);
            int exitCode = await workspace.RunScriptAsync("pwsh", ["-NoProfile", "-File", script], cancellationToken).ConfigureAwait(true);
            result = new BuildResult(exitCode == 0, exitCode, 1, logPath, exitCode == 0 ? "The Linux server was built."
                : "The Linux server didn't build (exit " + exitCode.ToString(CultureInfo.InvariantCulture) + "). Its logs: " + logPath, []);
        }
        log.BuildFinished(game.Product, result.Succeeded, result.Runs, 0);
        progress?.Report(result.Message);
        return result;
    }

    /// <summary>The first errors of a build log: the compiler's, the linker's, or the tool's own (the editor is open, say).</summary>
    public static IReadOnlyList<string> Errors(string log) =>
        ErrorLine().Matches(log).Select(match => match.Value.Trim()).Distinct(StringComparer.Ordinal).Take(ErrorsShown).ToList();

    [GeneratedRegex(@"^.*(?::\s(?:fatal\s)?error\s\w*\d+|\berror:\s|Unable to build while Live Coding).*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ErrorLine();
}
