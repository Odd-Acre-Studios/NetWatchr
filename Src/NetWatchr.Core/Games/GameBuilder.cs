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

    /// <summary>A networked game's dedicated server: Unity's Linux Dedicated Server target, development, into Build/LinuxServer.</summary>
    LinuxServer,
}

/// <summary>How a build ended: whether it worked, after how many runs, where its log is, and in a sentence.</summary>
public sealed record BuildResult(bool Succeeded, int ExitCode, int Runs, string LogPath, string Message, IReadOnlyList<string> CrashLogs);

/// <summary>What the builder needs from the machine (Platform in the app, fakes in tests).</summary>
public interface IBuildWorkspace
{
    /// <summary>The installed editor of that version, or null.</summary>
    string? EditorPath(string unityVersion);

    /// <summary>Runs an engine's editor within <see cref="EditorLimits"/> (it writes its log to the path in the arguments).</summary>
    Task<CompileRun> RunEditorAsync(string editor, IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    /// <summary>Runs a game's own build script, which sets its own limits, and returns its exit code.</summary>
    Task<int> RunScriptAsync(string shell, IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    /// <summary>Runs a compile within <see cref="CompileLimits"/>; when it ends, so has all it started.</summary>
    Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancellationToken);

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
}

/// <summary>
/// Builds a game's Windows player with the editor its project names, as the Odd Acre template's <c>build.ps1</c> does:
/// the same build methods and the same log (<c>Logs/build-Win64-Mono.log</c>), through <see cref="UnityRunner"/>. Then the check
/// that NetWatchr's telemetry is in a development build and in no other.
/// </summary>
public sealed partial class GameBuilder(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    public static IReadOnlyList<string> Arguments(GameProject game, BuildKind kind, string logPath, bool burst) =>
    [
        "-projectPath", game.Folder, "-batchmode", "-nographics", "-quit",
        .. burst ? Array.Empty<string>() : ["--burst-disable-compilation"],
        // The editor opens on the build's target, so it doesn't switch to it (and reimport) mid-run.
        .. kind == BuildKind.LinuxServer ? new[] { "-buildTarget", "Linux64", "-standaloneBuildSubtarget", "Server" } : new[] { "-buildTarget", "Win64" },
        "-executeMethod", game.BuildScript + "." + kind switch
        {
            BuildKind.Development => "PerformDevelopmentBuild",
            BuildKind.Il2Cpp => "PerformIl2CppBuild",
            BuildKind.LinuxServer => "PerformLinuxServerBuild",
            _ => "PerformBuild",
        },
        "-logFile", logPath,
    ];

    public static string LogPath(GameProject game, BuildKind kind = BuildKind.Development) =>
        Path.Combine(game.LogsFolder, kind switch
        {
            BuildKind.Il2Cpp => "build-Win64-IL2CPP.log",
            BuildKind.LinuxServer => "build-LinuxServer.log",
            _ => "build-Win64-Mono.log",
        });

    /// <summary>
    /// What a session runs: the Windows player of <paramref name="kind"/>, and for a networked game's development build its
    /// Linux dedicated server too (the server runs in a container, never as a Windows process; Matt, 2026-12-14; a release
    /// is the player alone, what ships). Stops at the first that fails.
    /// </summary>
    public async Task<BuildResult> BuildForSessionsAsync(GameProject game, BuildKind kind, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        BuildResult player = await BuildAsync(game, kind, progress, cancellationToken).ConfigureAwait(true);
        if (!player.Succeeded || !game.Networked || kind != BuildKind.Development)
            return player;
        BuildResult server = await BuildAsync(game, BuildKind.LinuxServer, progress, cancellationToken).ConfigureAwait(true);
        return server with { Runs = player.Runs + server.Runs, CrashLogs = [.. player.CrashLogs, .. server.CrashLogs],
            Message = server.Succeeded ? player.Message + " " + server.Message : server.Message };
    }

    /// <summary>The project's own setting for whether this kind of player is compiled with Burst.</summary>
    public static string BurstSettingsPath(GameProject game, BuildKind kind) =>
        Path.Combine(game.Folder, "ProjectSettings", kind == BuildKind.LinuxServer ? "BurstAotSettings_StandaloneLinux64.json" : "BurstAotSettings_StandaloneWindows.json");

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

        bool burst = PlayerHasBurst(game, kind, workspace);
        string what = F($"Building {game.Product} ({kind.ToString().ToLowerInvariant()})");
        UnityEnd end = await new UnityRunner(workspace, time, log)
            .RunAsync(game, what, kind.ToString(), editor, Arguments(game, kind, logPath, burst), logPath, null, null, progress, cancellationToken).ConfigureAwait(true);
        (int exitCode, int run, string text, IReadOnlyList<string> crashLogs) = (end.ExitCode, end.Runs, end.Log, end.KeptLogs);

        BuildResult result;
        if (exitCode != 0)
        {
            string why = end.ProjectInUse ? " " + UnityRunner.InUse : end.OutOfMemory ? F($" It had taken the {EditorLimits.ProcessMemory / EditorLimits.Gigabyte:0} GB of memory it may have; its log is kept in Logs/memory-stops.")
                : !UnityRunner.Licensed(text) ? " No Unity license was found for this Windows account." : "";
            result = new BuildResult(false, exitCode, run, logPath, F($"The build failed (Unity exited with {exitCode}).{why} See the log."), crashLogs);
        }
        else
        {
            bool hasTelemetry = kind == BuildKind.Il2Cpp
                ? MetadataNames(game.TelemetryAssembly, workspace.ReadBytes(Path.Combine(PlayRules.BuildFolder(game, Backend.Il2Cpp), game.Product + "_Data", "il2cpp_data", "Metadata", "global-metadata.dat")))
                : workspace.FileExists(Path.Combine(kind == BuildKind.LinuxServer ? game.ServerBuildFolder : game.BuildFolder, game.Product + "_Data", "Managed",
                    game.TelemetryAssembly + ".dll"));
            bool development = kind is BuildKind.Development or BuildKind.LinuxServer;
            result = hasTelemetry != development
                ? new BuildResult(false, 0, run, logPath, development
                    ? "The development build is missing NetWatchr's telemetry (" + game.TelemetryAssembly + ")."
                    : "The release build contains NetWatchr's telemetry (" + game.TelemetryAssembly + "); it must not.", crashLogs)
                : new BuildResult(true, 0, run, logPath, UnityRunner.Succeeded(text) ?? "Build succeeded.", crashLogs);
        }
        log.BuildFinished(game.Product, result.Succeeded, run, crashLogs.Count);
        progress?.Report(result.Message);
        return result;
    }

    /// <summary>Whether IL2CPP's metadata names the telemetry assembly (an IL2CPP build has no managed assemblies to look for).</summary>
    private static bool MetadataNames(string assembly, byte[]? metadata) =>
        metadata is not null && System.Text.Encoding.Latin1.GetString(metadata).Contains(assembly, StringComparison.Ordinal);

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"""EnableBurstCompilation""\s*:\s*false")]
    private static partial Regex BurstOff();
}
