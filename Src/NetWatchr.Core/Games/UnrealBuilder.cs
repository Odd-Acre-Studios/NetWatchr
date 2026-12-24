using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Core.Games;

/// <summary>
/// Builds an Unreal game's modules with the engine its project names (UnrealBuildTool, through the engine's own
/// <c>Build.bat</c>): one build that both the server and the clients run. With nothing changed it takes seconds. It leaves
/// a file beside the modules (<see cref="GameProject.BuildOutput"/>), since the tool rewrites nothing that's current.
/// </summary>
public sealed partial class UnrealBuilder(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    private const int ErrorsShown = 3;

    public static string LogPath(GameProject game) => Path.Combine(game.LogsFolder, "build-Win64-Unreal.log");

    public static IReadOnlyList<string> Arguments(GameProject game, string logPath) =>
        [game.ProjectName + "Editor", "Win64", "Development", "-Project=" + game.ProjectFile, "-WaitMutex", "-NoHotReloadFromIDE", "-Log=" + logPath];

    public async Task<BuildResult> BuildAsync(GameProject game, BuildKind kind, IProgress<string>? progress, CancellationToken cancellationToken)
    {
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
            log.BuildStarted(game.Product, kind.ToString(), 1);
            int exitCode = await workspace.RunEditorAsync(tool, Arguments(game, logPath), cancellationToken).ConfigureAwait(true);
            if (exitCode == 0)
            {
                workspace.WriteBytes(game.BuildOutput, Encoding.UTF8.GetBytes(time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC\n"));
                result = new BuildResult(true, 0, 1, logPath, "Build succeeded.", []);
            }
            else
            {
                IReadOnlyList<string> errors = Errors(workspace.ReadText(logPath) ?? "");
                result = Failed(1, "The build failed (exit " + exitCode.ToString(CultureInfo.InvariantCulture) + "). "
                    + (errors.Count > 0 ? string.Join(" | ", errors) : "See the log.")) with { ExitCode = exitCode };
            }
        }
        log.BuildFinished(game.Product, result.Succeeded, result.Runs, 0);
        progress?.Report(result.Message);
        return result;

        BuildResult Failed(int runs, string message) => new(false, -1, runs, logPath, message, []);
    }

    /// <summary>The first errors of a build log: the compiler's, the linker's, or the tool's own (the editor is open, say).</summary>
    public static IReadOnlyList<string> Errors(string log) =>
        ErrorLine().Matches(log).Select(match => match.Value.Trim()).Distinct(StringComparer.Ordinal).Take(ErrorsShown).ToList();

    [GeneratedRegex(@"^.*(?::\s(?:fatal\s)?error\s\w*\d+|\berror:\s|Unable to build while Live Coding).*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ErrorLine();
}
