using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Core.Games;

/// <summary>
/// Makes what runs without Unreal's editor: a game's Linux server, and its Windows game as players get it. The installed engine prepares the content while the
/// code compiles (before it, on a build server), then the two are put together. A networked server is Linux alone. A Windows one is only ever a part of a game that
/// starts it itself for playing alone (<see cref="GameManifest.BuiltInServer"/>; Matt, 2027-01-01).
/// </summary>
/// <remarks>
/// Epic's installed engine can't compile servers, nor games that leave the server's code out (<c>TargetType.Client</c>). An engine made from source does:
/// at <c>UE_SOURCE</c>, or beside the installed one with <c>_Source</c> after its name.
/// </remarks>
public sealed partial class UnrealPackager(IBuildWorkspace workspace, TimeProvider time, DiagLog log)
{
    /// <summary>In a server's folder: what it was built from, so that an unchanged one isn't built again.</summary>
    public const string MarkName = "built.txt";

    /// <summary>In a server's folder: what its container runs, for whoever starts one without NetWatchr.</summary>
    public const string StartName = "run.sh";

    /// <summary>In the Windows game's folder: the server it starts for playing alone, as in a Unity game.</summary>
    public const string BuiltInServerFolder = "Server";

    private const int ErrorsShown = 3;

    /// <summary>The first time, this compiles the engine's own code too.</summary>
    private static readonly CompileLimits s_code = CompileLimits.Ours with { Time = TimeSpan.FromMinutes(120) };

    /// <summary>Usually about a minute. Once .NET stopped in the middle of it, without a word, and it would have waited forever.</summary>
    private static readonly CompileLimits s_staging = CompileLimits.Ours with { Time = TimeSpan.FromMinutes(10) };

    /// <param name="Target">The build target's name.</param>
    /// <param name="Content">The platform its content is prepared for, which its staged folder is named for too.</param>
    /// <param name="Staging">What only this kind tells the staging step.</param>
    private sealed record Package(string What, string Target, string Platform, string Configuration, string Content, string Compiler, string Output, IReadOnlyList<string> Staging, bool IsServer)
    {
        /// <summary>Its program without an extension: Unreal says in the name how it was compiled, unless that is Development.</summary>
        public string Program => Target + (Configuration == "Development" ? "" : "-" + Platform + "-" + Configuration);
    }

    public static string LogsFolder(GameProject game, BuildKind kind) =>
        Path.Combine(game.LogsFolder, kind switch
        {
            BuildKind.LinuxServer => "build-LinuxServer",
            BuildKind.LinuxServerRelease => "build-LinuxServer-Release",
            BuildKind.Release => "build-Release",
            _ => "build-WindowsClient",
        });

    public async Task<BuildResult> BuildAsync(GameProject game, BuildKind kind, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        string logs = LogsFolder(game, kind);
        List<string> allLogs = [];
        int runs = 0;
        log.BuildStarted(game.Product, kind.ToString(), 1);
        string? problem = null;
        string failedLog = Path.Combine(logs, "code.log");
        string made = "";
        try
        {
            made = await MakeAsync().ConfigureAwait(true);
        }
        catch (PackagingException failed)
        {
            problem = failed.Message;
            failedLog = failed.Log ?? failedLog;
        }
        BuildResult result = new(problem is null, problem is null ? 0 : 1, runs, failedLog, problem ?? made, []) { Logs = allLogs };
        log.BuildFinished(game.Product, result.Succeeded, result.Runs, 0);
        progress?.Report(result.Message);
        return result;

        async Task<string> MakeAsync()
        {
            Package package = Plan(game, kind);
            string start = package.IsServer ? StartScript(game, package.Program) : "";
            string settings = package.Configuration + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(start)))[..12];
            string mark = Path.Combine(package.Output, MarkName);
            DateTimeOffset began = time.GetUtcNow();
            if (package.IsServer && Unchanged(game, mark, settings, progress))
                return package.What + ": nothing changed since it was built (" + package.Output + ").";

            string? builtIn = null;
            if (kind is BuildKind.Release or BuildKind.Packaged && game.Manifest.BuiltInServer)
                builtIn = await StageAsync(WindowsServer(game, kind == BuildKind.Release), Path.Combine(logs, "server")).ConfigureAwait(true);
            string from = await StageAsync(package, logs).ConfigureAwait(true);
            string beside = Path.Combine(from, BuiltInServerFolder);
            if (builtIn is not null && workspace.MirrorFolder(builtIn, beside, []) is null)
                throw new PackagingException("The game's own server couldn't be copied to " + beside + ". Is it running?", Staging(logs));
            // What a player kept beside the game stays.
            if (workspace.MirrorFolder(from, package.Output, ["Saved"]) is not { } size)
                throw new PackagingException(package.What + " couldn't be copied to " + package.Output + ". Is it running?", Staging(logs));
            if (package.IsServer)
            {
                workspace.WriteBytes(Path.Combine(package.Output, StartName), Encoding.UTF8.GetBytes(start));
                workspace.WriteBytes(mark, Encoding.UTF8.GetBytes(settings + " " + began.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) + "\n"));
            }
            return F($"Build succeeded: {package.What}{(builtIn is null ? "" : " with its own server")} ({package.Configuration}, {size / (1024.0 * 1024):0} MB, {package.Output}).");
        }

        static string Staging(string logs) => Path.Combine(logs, "staging", "Log.txt");

        // Compiles it, prepares its content, puts the two together and looks at the result. Returns its folder.
        async Task<string> StageAsync(Package package, string logs)
        {
            string code = Path.Combine(logs, "code.log"), content = Path.Combine(logs, "content.log"), staging = Staging(logs);
            allLogs.AddRange([code, content, staging]);
            progress?.Report("Building " + package.What + " of " + game.Product + " with Unreal " + game.EngineVersion + "...");
            Dictionary<string, string> environment = package.Platform == "Linux" ? new(StringComparer.Ordinal) { ["LINUX_MULTIARCH_ROOT"] = LinuxCompiler(game, package.Compiler) } : [];
            foreach (string old in new[] { code, content, staging })
                workspace.DeleteFile(old);

            // Side by side: one is the processor's work, the other mostly the disk's and the shader compiler's. When the code fails, the content's minutes are saved.
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task preparing = PrepareContentAsync(game, package, content, environment, progress, stop.Token);
            // The build server has 16 GB, which is not enough for both at once.
            if (workspace.IsBuildServer)
                await preparing.ConfigureAwait(true);
            try
            {
                await CompileAsync(game, kind, package.What + "'s code didn't build", Path.Combine(package.Compiler, "Engine", "Build", "BatchFiles", "Build.bat"),
                    [package.Target, package.Platform, package.Configuration, "-Project=" + game.ProjectFile, "-WaitMutex", "-NoHotReloadFromIDE", "-Log=" + code, .. UnrealBuilder.Cores(workspace.Cores)],
                    s_code, environment, code, progress, cancellationToken).ConfigureAwait(true);
            }
            catch
            {
                await stop.CancelAsync().ConfigureAwait(true);
                await Task.WhenAny(preparing).ConfigureAwait(true);
                throw;
            }
            await preparing.ConfigureAwait(true);

            progress?.Report("Putting " + package.What + " together...");
            string staged = Path.Combine(game.Folder, "Saved", "StagedBuilds");
            string from = Path.Combine(staged, package.Content);
            // From the last build, when this one is to have none or another.
            workspace.DeleteFolder(Path.Combine(from, BuiltInServerFolder));
            // The tool keeps its log where this says. Its own place is the engine's, which other games use at the same time.
            environment["uebp_LogFolder"] = Path.GetDirectoryName(staging)!;
            await CompileAsync(game, kind, package.What + " couldn't be put together", Path.Combine(package.Compiler, "Engine", "Build", "BatchFiles", "RunUAT.bat"),
                ["BuildCookRun", "-project=" + game.ProjectFile, "-WaitForUATMutex", "-noP4", "-utf8output", "-unattended", "-skipbuild", "-skipcook", "-stage", "-pak", "-iostore", "-nodebuginfo",
                    .. package.Staging, "-stagingdirectory=" + staged], s_staging, environment, staging, progress, cancellationToken).ConfigureAwait(true);

            Look(game, package, from, staging);
            return from;
        }

        async Task CompileAsync(GameProject of, BuildKind what, string failed, string tool, IReadOnlyList<string> arguments, CompileLimits limits,
            IReadOnlyDictionary<string, string> environment, string logPath, IProgress<string>? to, CancellationToken cancel)
        {
            using IDisposable turn = await BuildTurns.WaitAsync(workspace, time, tool, of.Product, to, cancel).ConfigureAwait(true);
            CompileEnd end = await limits.RunAsync(
                run =>
                {
                    runs++;
                    return workspace.CompileAsync(tool, arguments, limits, environment, cancel);
                },
                () => workspace.ReadText(logPath) ?? "",
                (run, why, again) =>
                {
                    log.CompilerBroke(of.Product, why, UnrealBuilder.Gigabytes(run), again);
                    if (again)
                        to?.Report(UnrealBuilder.Blame(run, why) + " Trying once more.");
                }).ConfigureAwait(true);
            if (end.Run.ExitCode == 0)
                return;
            IReadOnlyList<string> errors = UnrealBuilder.Errors(workspace.ReadText(logPath) ?? "");
            throw new PackagingException(failed + (end.Broke is null ? F($" (exit {end.Run.ExitCode}). ") : ". " + UnrealBuilder.Blame(end.Run, end.Broke) + " It was tried twice. ")
                + (errors.Count > 0 ? string.Join(" | ", errors) : "See the log: " + logPath), logPath);
        }
    }

    /// <summary>The server that goes in the Windows game's own folder.</summary>
    private Package WindowsServer(GameProject game, bool release)
    {
        string configuration = release ? "Shipping" : "Development";
        return new Package("The game's own server", ServerTarget(game), "Win64", configuration, "WindowsServer", FromSource(game), "",
            ["-server", "-noclient", "-serverplatform=Win64", "-serverconfig=" + configuration], true);
    }

    private string ServerTarget(GameProject game)
    {
        string server = game.ProjectName + "Server";
        return workspace.FileExists(TargetFile(game, server)) ? server : throw new PackagingException("The game has no server: " + TargetFile(game, server) + " is missing.");
    }

    private static string TargetFile(GameProject game, string name) => Path.Combine(game.Folder, "Source", name + ".Target.cs");

    private string FromSource(GameProject game)
    {
        string source = workspace.EnvironmentVariable("UE_SOURCE") is { Length: > 0 } named ? named : game.EngineFolder + "_Source";
        return HasTools(source) ? source : throw new PackagingException("This needs the engine made from source, and there is none at " + source + ". Set UE_SOURCE to it.");
    }

    private bool HasTools(string engine) => workspace.FileExists(Path.Combine(engine, "Engine", "Build", "BatchFiles", "Build.bat"));

    private Package Plan(GameProject game, BuildKind kind)
    {
        if (game.EngineFolder.Length == 0 || !HasTools(game.EngineFolder))
            throw new PackagingException("Unreal Engine " + game.EngineVersion + " isn't installed (set UE_ROOT to the folder that holds UE_" + game.EngineVersion + ").");
        if (kind == BuildKind.Il2Cpp || kind == BuildKind.LinuxClient)
            throw new PackagingException("Only Unity games have this kind of build.");
        bool release = kind is BuildKind.Release or BuildKind.LinuxServerRelease;
        string configuration = release ? "Shipping" : "Development";
        if (kind is BuildKind.LinuxServer or BuildKind.LinuxServerRelease)
        {
            return new Package("The Linux server", ServerTarget(game), "Linux", configuration, "LinuxServer", FromSource(game), kind == BuildKind.LinuxServer ? game.ServerBuildFolder : game.ShippedServerFolder,
                ["-server", "-noclient", "-serverplatform=Linux", "-serverconfig=" + configuration], true);
        }

        // A game with a target of its own for players has it beside the editor's, as <name>Client.
        string target = workspace.FileExists(TargetFile(game, game.ProjectName + "Client")) ? game.ProjectName + "Client" : game.ProjectName;
        bool clientOnly = TargetKind().Match(workspace.ReadText(TargetFile(game, target)) ?? "") is { Success: true } type && type.Groups[1].Value == "Client";
        return new Package("The Windows game", target, "Win64", configuration, clientOnly ? "WindowsClient" : "Windows", clientOnly ? FromSource(game) : game.EngineFolder, game.PackageFolder(release),
            [.. clientOnly ? ["-client"] : Array.Empty<string>(), "-platform=Win64", "-clientconfig=" + configuration, "-target=" + target], false);
    }

    /// <summary>Epic's own compiler for this engine's Linux programs: where <c>LINUX_MULTIARCH_ROOT</c> says, or in <c>LinuxToolchain</c> beside the engines.</summary>
    private string LinuxCompiler(GameProject game, string source)
    {
        string? folder = workspace.EnvironmentVariable("LINUX_MULTIARCH_ROOT");
        if (string.IsNullOrEmpty(folder))
        {
            string named = Path.Combine(source, "Engine", "Config", "Linux", "Linux_SDK.json");
            string version;
            try
            {
                using JsonDocument document = JsonDocument.Parse(workspace.ReadText(named) ?? "");
                version = document.RootElement.GetProperty("MainVersion").GetString()!;
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new PackagingException(named + " doesn't say which Linux compiler the engine needs.");
            }
            folder = Path.Combine(Path.GetDirectoryName(game.EngineFolder) ?? "", "LinuxToolchain", version) + Path.DirectorySeparatorChar;
        }
        return workspace.FolderExists(Path.Combine(folder, "x86_64-unknown-linux-gnu")) ? folder : throw new PackagingException("There is no Linux compiler at " + folder + ". Set LINUX_MULTIARCH_ROOT to it.");
    }

    private bool Unchanged(GameProject game, string mark, string settings, IProgress<string>? progress)
    {
        string[] words = (workspace.ReadText(mark) ?? "").Trim().Split(' ');
        if (words.Length != 3 || words[0] + " " + words[1] != settings
            || !DateTimeOffset.TryParse(words[2], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset built))
            return false;
        string[] parts = [.. new[] { "Source", "Config", "Content", "Plugins" }.Select(each => Path.Combine(game.Folder, each)), game.ProjectFile];
        if (workspace.LastChange(parts) is not { } last || last.At <= built)
            return true;
        progress?.Report("Changed since the last server: " + last.Path);
        return false;
    }

    private async Task PrepareContentAsync(GameProject game, Package package, string logPath, IReadOnlyDictionary<string, string> environment, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        string editor = Path.Combine(game.EngineBinaries, "UnrealEditor-Cmd.exe");
        string[] arguments = [game.ProjectFile, "-run=cook", "-targetplatform=" + package.Content, "-cookincremental", "-unattended", "-nosplash",
            .. package.IsServer ? ["-nullrhi"] : Array.Empty<string>(), "-DisablePython", "-abslog=" + logPath];
        for (int run = 1; ; run++)
        {
            CompileRun ended = await workspace.RunEditorAsync(editor, arguments, environment, cancellationToken).ConfigureAwait(true);
            if (ended.ExitCode == 0)
                return;
            string said = workspace.ReadText(logPath) ?? "";
            // The editor itself falls over now and then, at a different place each time. Content that is wrong fails at once.
            if (run == 1 && !EditorLimits.Reached(ended) && EditorCrash().IsMatch(said))
            {
                progress?.Report("The editor crashed while it prepared the content. Trying once more.");
                continue;
            }
            List<string> errors = ContentError().Matches(said).Select(each => each.Groups[1].Value.Trim()).Distinct(StringComparer.Ordinal).Take(ErrorsShown).ToList();
            throw new PackagingException(package.What + F($"'s content couldn't be prepared (exit {ended.ExitCode}). ") + (errors.Count > 0 ? string.Join(" | ", errors) : "See the log: " + logPath), logPath);
        }
    }

    /// <summary>Looks at what was put together, before it takes the place of the last one that worked.</summary>
    private void Look(GameProject game, Package package, string staged, string logPath)
    {
        string binaries = Path.Combine(staged, game.ProjectName, "Binaries", package.Platform);
        string program = Path.Combine(binaries, package.Program + (package.Platform == "Win64" ? ".exe" : ""));
        if (!workspace.FileExists(program))
            throw new PackagingException(package.What + " has no program: " + program + " is missing.", logPath);
        if (!package.IsServer && workspace.Files(staged, "*Server*.exe") is { Count: > 0 } servers)
            throw new PackagingException("There is a Windows server in it that NetWatchr didn't put there: " + servers[0] + ". A game that starts its own for playing alone says \"builtInServer\": true in "
                + GameManifest.FileName + ".", logPath);
        if (KitProblem(game, package, workspace.ReadBytes(program) ?? [], TelemetryTrace.Find(workspace.Files(staged, "*"), workspace.ReadBytes)) is { } kit)
            throw new PackagingException(kit, logPath);
        string contents = string.Concat(workspace.Files(staged, "Manifest_UFSFiles_*.txt").Select(workspace.ReadText));
        foreach (string map in workspace.Files(Path.Combine(game.Folder, "Content", "World", "Maps"), "*.umap").Select(each => Path.GetFileName(each)))
        {
            if (!contents.Contains("/" + map, StringComparison.OrdinalIgnoreCase))
                throw new PackagingException(map + " isn't in it. List it in Config/DefaultGame.ini (MapsToCook).", logPath);
        }
    }

    /// <summary>A program that has the kit names its plugin: as Unreal writes text, two bytes to a letter, or as the compiler writes names.</summary>
    /// <param name="telemetry">The file with telemetry in it, the kit's or a game's own.</param>
    private static string? KitProblem(GameProject game, Package package, byte[] code, string? telemetry)
    {
        bool has = UnityBuildCheck.Contains(code, GameProject.UnrealKit) || code.AsSpan().IndexOf(Encoding.Unicode.GetBytes(GameProject.UnrealKit)) >= 0;
        bool release = package.Configuration == "Shipping";
        return has && release ? package.What + " is a release and contains NetWatchr's kit; it must not."
            : release && telemetry is not null ? package.What + " is a release and contains NetWatchr's telemetry (" + telemetry + "); it must not."
            : !has && !release && game.HasKit ? package.What + " has no kit in it, though the game does: its .uproject or its Build.cs leaves it out." : null;
    }

    /// <summary>What the server's container runs (<see cref="UnrealRules.Server"/>), as a file: <c>/bin/sh /server/run.sh &lt;arguments&gt;</c>.</summary>
    private static string StartScript(GameProject game, string program) =>
        "#!/bin/sh\n# Starts the server in its container: docker run ... /bin/sh /server/run.sh <arguments>\n"
        + "mkdir -p /user/Saved\nchown 1000:1000 /user /user/Saved 2>/dev/null || true\n"
        + "set -- " + game.ProjectName + "/Binaries/Linux/" + program + " " + game.ProjectName + " \"$@\"\n"
        + UnrealRules.ServerScript.Replace("; ", "\n", StringComparison.Ordinal) + "\n";

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    /// <summary>Why it can't be made, and the log that says more.</summary>
    private sealed class PackagingException(string message, string? log = null) : Exception(message)
    {
        public string? Log { get; } = log;
    }

    [GeneratedRegex(@"^\s*Type\s*=\s*TargetType\.(\w+)", RegexOptions.Multiline)]
    private static partial Regex TargetKind();

    [GeneratedRegex(@"Unhandled Exception|LogWindows: Error: Fatal error")]
    private static partial Regex EditorCrash();

    [GeneratedRegex(@"^(?:\[[^\]]*\])*(Log\w+: Error: .+)$", RegexOptions.Multiline)]
    private static partial Regex ContentError();
}
