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

    /// <summary>Runs Unity's editor within <see cref="EditorLimits"/> (it writes its log to the path in the arguments).</summary>
    Task<CompileRun> RunUnityAsync(string editor, IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    /// <summary>Runs a game's own build script, which sets its own limits, and returns its exit code.</summary>
    Task<int> RunScriptAsync(string shell, IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    /// <summary>Runs a compile within <see cref="CompileLimits"/>; when it ends, so has all it started.</summary>
    Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    string? ReadText(string path);

    byte[]? ReadBytes(string path);

    void WriteBytes(string path, byte[] bytes);

    void DeleteFolder(string path);

    void CopyFile(string from, string to);

    bool FileExists(string path);
}

/// <summary>
/// Builds a game's Windows player with the editor its project names, as the Odd Acre template's <c>build.ps1</c> does:
/// the same build methods, the same log (<c>Logs/build-Win64-Mono.log</c>), and the same handling of the Burst
/// compiler's known crash (IN-163542): a run that crashed runs again, up to twice, after clearing Burst's cache, its
/// log kept in <c>Logs/burst-crashes/</c> and <c>ProjectSettings.asset</c> put back as it was. Then the check that NetWatchr's
/// telemetry is in a development build and in no other.
/// </summary>
public sealed partial class GameBuilder(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    public const int Runs = 3;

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
    public static bool PlayerHasBurst(string? settings) => settings is null || !BurstOff().IsMatch(settings);

    /// <summary>Whether a Unity log shows the Burst compiler's crash (build.ps1's Save-BurstCrashLog patterns).</summary>
    public static bool BurstCrashed(string log) => BurstCrash().IsMatch(log);

    /// <summary>A licensed editor logs this early; without it a failure is nearly always the license.</summary>
    public static bool Licensed(string log) => log.Contains("Successfully resolved entitlement details", StringComparison.Ordinal);

    /// <summary>The build script's own last line, <c>Build succeeded: ...</c>, if there is one.</summary>
    public static string? Succeeded(string log) => SucceededLine().Matches(log) is { Count: > 0 } lines ? lines[^1].Value.TrimEnd('\r') : null;

    /// <summary>How often the log is read while the editor runs, for its "Build succeeded" line.</summary>
    public static readonly TimeSpan LogCheckEvery = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the editor gets to exit once its log says the build succeeded. Past it, it's stopped and the build counts
    /// (2026-12-16: the Linux server built in 19 s, then the editor never exited and Start waited 10 minutes).
    /// </summary>
    public static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Runs the editor, watching its log: once the build succeeded, it gets <see cref="ExitGrace"/> to exit, then it's
    /// stopped. Returns how it ended (exit code 0 when stopped after a success) and whether it had to be stopped.
    /// </summary>
    private async Task<(CompileRun Run, bool Stopped)> RunWatchedAsync(string editor, IReadOnlyList<string> arguments, string logPath, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<CompileRun> editorRun = workspace.RunUnityAsync(editor, arguments, stop.Token);
        DateTimeOffset? succeededAt = null;
        while (!editorRun.IsCompleted)
        {
            await Task.WhenAny(editorRun, Task.Delay(LogCheckEvery, time, cancellationToken)).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            if (editorRun.IsCompleted)
                break;
            if (succeededAt is null && Succeeded(workspace.ReadText(logPath) ?? "") is not null)
                succeededAt = time.GetUtcNow();
            if (succeededAt is { } at && time.GetUtcNow() - at >= ExitGrace)
            {
                stop.Cancel();
                try
                {
                    await editorRun.ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    // Stopped, as asked.
                }
                return (new CompileRun(0, false, 0), true);
            }
        }
        return (await editorRun.ConfigureAwait(true), false);
    }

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

        string settingsPath = Path.Combine(game.Folder, "ProjectSettings", "ProjectSettings.asset");
        byte[]? settingsBefore = workspace.ReadBytes(settingsPath);
        var crashLogs = new List<string>();
        byte[]? burstSettings = workspace.ReadBytes(BurstSettingsPath(game, kind));
        bool burst = PlayerHasBurst(burstSettings is null ? null : System.Text.Encoding.UTF8.GetString(burstSettings));
        int exitCode = -1;
        bool outOfMemory = false;
        int run = 0;
        string text = "";
        while (run < Runs)
        {
            run++;
            progress?.Report(F($"Building {game.Product} ({kind.ToString().ToLowerInvariant()}) with Unity {game.EngineVersion}, run {run}..."));
            log.BuildStarted(game.Product, kind.ToString(), run);
            (CompileRun ended, bool stopped) = await RunWatchedAsync(editor, Arguments(game, kind, logPath, burst), logPath, cancellationToken).ConfigureAwait(true);
            exitCode = ended.ExitCode;
            outOfMemory = EditorLimits.Reached(ended);
            if (ended.LargestProcess > 0)
                progress?.Report(F($"Unity took {ended.LargestProcess / EditorLimits.Gigabyte:0.0} GB of memory at most."));
            text = workspace.ReadText(logPath) ?? "";
            if (stopped)
            {
                log.BuildStopped(game.Product, kind.ToString(), ExitGrace);
                progress?.Report(F($"Unity built it but didn't exit within {ExitGrace.TotalSeconds:0} s; stopped it. The build stands."));
                // Stopped mid-shutdown: put back the project settings a build changes and restores on its way out.
                byte[]? settingsNow = workspace.ReadBytes(settingsPath);
                if (settingsBefore is not null && (settingsNow is null || !settingsNow.AsSpan().SequenceEqual(settingsBefore)))
                    workspace.WriteBytes(settingsPath, settingsBefore);
            }
            bool crashed = BurstCrashed(text);
            if (crashed)
            {
                crashLogs.Add(KeepLog(game, logPath, "burst-crashes"));
                byte[]? settingsAfter = workspace.ReadBytes(settingsPath);
                if (settingsBefore is not null && (settingsAfter is null || !settingsAfter.AsSpan().SequenceEqual(settingsBefore)))
                    workspace.WriteBytes(settingsPath, settingsBefore);
            }
            if (outOfMemory)
            {
                // Not run again: whatever grew would only do it twice. The log has where Unity was when it was refused more.
                log.EditorOutOfMemory(game.Product, kind.ToString(), EditorLimits.ProcessMemory / EditorLimits.Gigabyte);
                KeepLog(game, logPath, "memory-stops");
                break;
            }
            if (exitCode == 0 || !crashed)
                break;
            if (run < Runs)
            {
                workspace.DeleteFolder(Path.Combine(game.Folder, "Library", "BurstCache"));
                progress?.Report("The Burst compiler crashed (the known bug); cleared its cache, running Unity again.");
            }
        }

        BuildResult result;
        if (exitCode != 0)
        {
            string why = outOfMemory ? F($" It had taken the {EditorLimits.ProcessMemory / EditorLimits.Gigabyte:0} GB of memory it may have; its log is kept in Logs/memory-stops.")
                : !Licensed(text) ? " No Unity license was found for this Windows account." : "";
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
                : new BuildResult(true, 0, run, logPath, Succeeded(text) ?? "Build succeeded.", crashLogs);
        }
        log.BuildFinished(game.Product, result.Succeeded, run, crashLogs.Count);
        progress?.Report(result.Message);
        return result;
    }

    /// <summary>Whether IL2CPP's metadata names the telemetry assembly (an IL2CPP build has no managed assemblies to look for).</summary>
    private static bool MetadataNames(string assembly, byte[]? metadata) =>
        metadata is not null && System.Text.Encoding.Latin1.GetString(metadata).Contains(assembly, StringComparison.Ordinal);

    private string KeepLog(GameProject game, string logPath, string folder)
    {
        string copy = Path.Combine(game.LogsFolder, folder,
            time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "Z-" + Path.GetFileName(logPath));
        workspace.CopyFile(logPath, copy);
        return copy;
    }

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"Burst compiler failed|Burst compiler \(.*\) failed|Unexpected error in Burst compilation")]
    private static partial Regex BurstCrash();

    [GeneratedRegex(@"""EnableBurstCompilation""\s*:\s*false")]
    private static partial Regex BurstOff();

    [GeneratedRegex(@"^Build succeeded: .*$", RegexOptions.Multiline)]
    private static partial Regex SucceededLine();
}
