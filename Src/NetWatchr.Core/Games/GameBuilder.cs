using System.Globalization;
using System.Text.RegularExpressions;
using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Core.Games;

public enum BuildKind
{
    /// <summary>What playtests and NetWatchr run: network emulation and NetWatchr's telemetry are in it.</summary>
    Development,

    /// <summary>What ships: neither is in it.</summary>
    Release,

    /// <summary>The occasional IL2CPP check build (release settings), into Build/Win64-IL2CPP.</summary>
    Il2Cpp,

    /// <summary>A networked game's dedicated server for Linux, development, into Build/LinuxServer.</summary>
    LinuxServer,

    /// <summary>The same server as a release. Unity: into the release's own folder, which ships it. Unreal: into Build/LinuxServer-Release.</summary>
    LinuxServerRelease,

    /// <summary>Unity: the Linux game, development, into Build/LinuxClient: a check's bots on a Linux computer.</summary>
    LinuxClient,

    /// <summary>Unreal: the Windows game packaged as players get it, but a development build, into Build/WindowsClient.</summary>
    Packaged,
}

/// <summary>How a build ended: whether it worked, after how many runs, where its log is, and in a sentence.</summary>
public sealed record BuildResult(bool Succeeded, int ExitCode, int Runs, string LogPath, string Message, IReadOnlyList<string> CrashLogs)
{
    /// <summary>Every log of the build, when there is more than one.</summary>
    public IReadOnlyList<string> Logs { get; init; } = [LogPath];
}

/// <summary>What the builder needs from the machine (Platform in the app, fakes in tests).</summary>
public interface IBuildWorkspace
{
    /// <summary>On a build server: each of Unity's targets keeps a Library, and a run that hangs is stopped.</summary>
    bool IsBuildServer { get; }

    /// <summary>How many of the processor's cores (as Windows counts them) everything run here may use together; null for all.</summary>
    int? Cores => null;

    /// <summary>Asks for the turn to run a build tool that runs once at a time on a computer.</summary>
    /// <param name="who">Whose build it is, for whoever has to wait.</param>
    BuildTurn TakeTurn(string tool, string who) => new(new MemoryStream(), "");

    /// <summary>The installed editor of that version, or null.</summary>
    string? EditorPath(string unityVersion);

    string? EnvironmentVariable(string name);

    /// <summary>Runs an engine's editor within <see cref="EditorLimits"/> (it writes its log to the path in the arguments).</summary>
    Task<CompileRun> RunEditorAsync(string editor, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken);

    /// <summary>Runs a compile within its limits; when it ends, so has all it started.</summary>
    Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CompileLimits limits, IReadOnlyDictionary<string, string>? environment,
        CancellationToken cancellationToken);

    /// <summary>Runs a program in a folder and returns its exit code and everything it printed.</summary>
    Task<(int ExitCode, string Output)> RunForTextAsync(string tool, IReadOnlyList<string> arguments, string folder, CancellationToken cancellationToken);

    string? ReadText(string path);

    byte[]? ReadBytes(string path);

    void WriteBytes(string path, byte[] bytes);

    /// <summary>False when another program has it open.</summary>
    bool DeleteFile(string path);

    /// <summary>Whether another program has the file open.</summary>
    bool IsInUse(string path);

    void DeleteFolder(string path);

    void CopyFile(string from, string to);

    bool FileExists(string path);

    bool FolderExists(string path);

    /// <summary>The files in a folder and all below it whose names match; none when it isn't there.</summary>
    IReadOnlyList<string> Files(string folder, string pattern);

    /// <summary>Renames a folder, all of it or, when a file in it is open, nothing (false).</summary>
    bool MoveFolder(string from, string to);

    /// <summary>Makes a folder the same as another, and returns how many bytes it holds, or null when a file in it is open.</summary>
    /// <param name="leave">Names of folders that are neither copied nor removed, at any depth.</param>
    long? MirrorFolder(string from, string to, IReadOnlyList<string> leave);

    /// <summary>The newest of these files and everything in these folders, by when it was written or got here.</summary>
    (string Path, DateTimeOffset At)? LastChange(IReadOnlyList<string> paths);
}

/// <summary>
/// Builds a game with the editor its project names, through <see cref="UnityRunner"/>: the methods of its build script, one for each
/// <see cref="BuildKind"/>. Then the look at what came out (<see cref="UnityBuildCheck"/>). Unreal games go to <see cref="UnrealBuilder"/>.
/// </summary>
public sealed partial class GameBuilder(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    public static IReadOnlyList<string> Arguments(GameProject game, BuildKind kind, string logPath, bool burst) =>
    [
        "-projectPath", game.Folder, "-batchmode", "-nographics", "-quit",
        .. burst ? Array.Empty<string>() : ["--burst-disable-compilation"],
        // The editor opens on the build's target, so it doesn't switch to it (and reimport) mid-run.
        .. kind switch
        {
            BuildKind.LinuxServer or BuildKind.LinuxServerRelease => new[] { "-buildTarget", Linux, "-standaloneBuildSubtarget", "Server" },
            _ => ["-buildTarget", Target(kind)],
        },
        "-executeMethod", game.BuildScript + "." + Method(kind),
        "-logFile", logPath,
    ];

    private const string Linux = "Linux64";

    private static string Target(BuildKind kind) => kind is BuildKind.LinuxServer or BuildKind.LinuxServerRelease or BuildKind.LinuxClient ? Linux : UnityLibrary.Windows;

    public static string Method(BuildKind kind) => kind switch
    {
        BuildKind.Development => "PerformDevelopmentBuild",
        BuildKind.Il2Cpp => "PerformIl2CppBuild",
        BuildKind.LinuxServer => "PerformLinuxServerBuild",
        BuildKind.LinuxServerRelease => "PerformReleaseLinuxServerBuild",
        BuildKind.LinuxClient => "PerformLinuxClientBuild",
        _ => "PerformBuild",
    };

    public static string LogPath(GameProject game, BuildKind kind = BuildKind.Development) =>
        Path.Combine(game.LogsFolder, kind switch
        {
            BuildKind.Il2Cpp => "build-Win64-IL2CPP.log",
            BuildKind.LinuxServer => "build-LinuxServer.log",
            BuildKind.LinuxServerRelease => "build-LinuxServer-Release.log",
            BuildKind.LinuxClient => "build-LinuxClient.log",
            _ => "build-Win64-Mono.log",
        });

    /// <summary>
    /// What a session runs: the Windows player of <paramref name="kind"/>, and for a networked game's development build its
    /// Linux dedicated server too (the server runs in a container, never as a Windows process; Matt, 2026-12-14; a release
    /// is the player alone, what ships). Stops at the first that fails.
    /// </summary>
    public async Task<BuildResult> BuildForSessionsAsync(GameProject game, BuildKind kind, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (game.Engine == GameEngine.Unreal && kind != BuildKind.Development)
        {
            BuildResult refused = new(false, -1, 0, "", "Sessions of an Unreal game run its development build. A release is made with the release build alone.", []);
            progress?.Report(refused.Message);
            return refused;
        }
        BuildResult player = await BuildAsync(game, kind, progress, cancellationToken).ConfigureAwait(true);
        if (!player.Succeeded || !game.Networked || kind != BuildKind.Development)
            return player;
        BuildResult server = await BuildAsync(game, BuildKind.LinuxServer, progress, cancellationToken).ConfigureAwait(true);
        return server with { Runs = player.Runs + server.Runs, Logs = [.. player.Logs, .. server.Logs], CrashLogs = [.. player.CrashLogs, .. server.CrashLogs],
            Message = server.Succeeded ? player.Message + " " + server.Message : server.Message };
    }

    /// <summary>The project's own setting for whether this kind of player is compiled with Burst.</summary>
    public static string BurstSettingsPath(GameProject game, BuildKind kind) =>
        Path.Combine(game.Folder, "ProjectSettings", Target(kind) == Linux ? "BurstAotSettings_StandaloneLinux64.json" : "BurstAotSettings_StandaloneWindows.json");

    /// <summary>
    /// Whether those settings turn Burst off for the player. The editor then builds without it too: it can only crash there
    /// (IN-163542). A project that ships with Burst, or doesn't say, keeps it.
    /// </summary>
    public static bool PlayerHasBurst(GameProject game, BuildKind kind, IBuildWorkspace workspace) =>
        workspace.ReadBytes(BurstSettingsPath(game, kind)) is not { } settings || !BurstOff().IsMatch(System.Text.Encoding.UTF8.GetString(settings));

    public async Task<BuildResult> BuildAsync(GameProject game, BuildKind kind, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (game.Engine == GameEngine.Unreal)
            return await new UnrealBuilder(workspace, time, log).BuildAsync(game, kind, progress, cancellationToken).ConfigureAwait(true);
        string? editor = workspace.EditorPath(game.EngineVersion);
        string logPath = LogPath(game, kind);
        if (editor is null)
        {
            var missing = new BuildResult(false, -1, 0, logPath, "Unity " + game.EngineVersion + " isn't installed (the Unity Hub's editors folder).", []);
            log.BuildFinished(game.Product, succeeded: false, runs: 0, burstCrashes: 0);
            progress?.Report(missing.Message);
            return missing;
        }

        if (kind == BuildKind.Packaged)
            return Refused("Only Unreal games are packaged: a Unity build is what players get.");
        if (kind == BuildKind.LinuxServerRelease && !workspace.FileExists(game.Executable))
            return Refused("There is no game in " + game.BuildFolder + " to put the server in. Make the release first: that empties its folder.");

        bool burst = PlayerHasBurst(game, kind, workspace);
        string what = F($"Building {game.Product} ({kind.ToString().ToLowerInvariant()})");
        UnityEnd end = await new UnityRunner(workspace, time, log)
            .RunAsync(game, what, kind.ToString(), editor, Arguments(game, kind, logPath, burst), Target(kind), logPath, null, progress, cancellationToken).ConfigureAwait(true);
        (int exitCode, int run, string text, IReadOnlyList<string> crashLogs) = (end.ExitCode, end.Runs, end.Log, end.KeptLogs);

        BuildResult result;
        if (exitCode != 0)
        {
            string why = end.ProjectInUse ? " " + UnityRunner.InUse : end.OutOfMemory ? F($" It had taken the {EditorLimits.ProcessMemory / EditorLimits.Gigabyte:0} GB of memory it may have; its log is kept in Logs/memory-stops.")
                : !UnityRunner.Licensed(text) ? " No Unity license was found for this Windows account."
                : NoMethod().IsMatch(text) ? " Its build script, " + game.BuildScript + ", has no method " + Method(kind) + "." : "";
            result = new BuildResult(false, exitCode, run, logPath, F($"The build failed (Unity exited with {exitCode}).{why} See the log."), crashLogs);
        }
        else
        {
            string? problem = UnityRunner.Succeeded(text) is null ? "Unity exited with 0, but its log has no line \"Build succeeded: ...\" from the game's build script." : UnityBuildCheck.Problem(game, kind, workspace);
            result = new BuildResult(problem is null, 0, run, logPath, problem ?? UnityRunner.Succeeded(text)!, crashLogs);
        }
        log.BuildFinished(game.Product, result.Succeeded, run, crashLogs.Count);
        progress?.Report(result.Message);
        return result;

        BuildResult Refused(string message)
        {
            progress?.Report(message);
            return new BuildResult(false, -1, 0, logPath, message, []);
        }
    }

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"""EnableBurstCompilation""\s*:\s*false")]
    private static partial Regex BurstOff();

    [GeneratedRegex(@"executeMethod method '?\w+'? in class '?[\w.]+'? could not be found")]
    private static partial Regex NoMethod();
}
