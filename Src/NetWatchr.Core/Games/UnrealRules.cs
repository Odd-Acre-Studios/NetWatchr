using System.Globalization;
using System.Text.RegularExpressions;
using NetWatchr.Core.Driving;

namespace NetWatchr.Core.Games;

/// <summary>
/// The command lines of an Unreal game's processes, and how its log reads: the Unreal side of <see cref="LaunchRules"/>
/// and <see cref="PlayRules"/>. A development build is the project's own modules, run by the installed engine
/// (<c>UnrealEditor -game</c>), which needs no cooking; the dedicated server is the game's own Linux build, in a container as
/// a Unity game's is (Matt, 2026-12-26: "No server should ever be Windows").
/// </summary>
public static partial class UnrealRules
{
    /// <summary>How long a server gets to load its map and register before the clients start anyway.</summary>
    public static readonly TimeSpan ServerWait = TimeSpan.FromMinutes(3);

    /// <summary>A single-player session of a game that runs by itself (not <see cref="GameManifest.SinglePlayerOnServer"/>).</summary>
    public static IReadOnlyList<string> Play(GameProject game, PlayPlan plan, string? log, string? sessionFolder)
    {
        List<string> arguments = [game.ProjectFile, "-game", .. Common];
        if (log is not null)
            arguments.Add("-abslog=" + log);
        if (sessionFolder is not null)
            arguments.AddRange(["-session=" + sessionFolder, "-telemetryLogs=" + sessionFolder]);
        if (plan.Headless)
            arguments.AddRange(Headless);
        else if (plan.Fullscreen)
            arguments.Add("-fullscreen");
        else
            arguments.AddRange(Window(game.Manifest.WindowWidth, game.Manifest.WindowHeight));
        if (plan.Seed is int seed)
            arguments.Add("-seed=" + Text(seed));
        arguments.AddRange(plan.Extra);
        return arguments;
    }

    /// <summary>
    /// What the server's container runs, given the server's executable and its arguments. Reading a mounted Windows folder is
    /// slow: an Unreal server took 80 seconds to start from one, and takes 3 from Docker's own storage. So each build is copied
    /// there once, and the two used last are kept. Unreal refuses to run as root.
    /// </summary>
    internal const string ServerScript =
        "set -e; build=$(find /server -type f -printf '%s %T@ %P\\n' | sort | md5sum | cut -c1-12); " +
        "if [ ! -d /builds/$build ]; then copy=/builds/copy-$(hostname); cp -r /server $copy; " +
        "mv -T $copy /builds/$build 2>/dev/null || rm -rf $copy; fi; " +
        "touch /builds/$build; ls -dt /builds/* | tail -n +3 | xargs -r rm -rf; " +
        "server=/builds/$build/$1; shift; export HOME=/user; exec setpriv --reuid=1000 --regid=1000 --clear-groups $server \"$@\"";

    /// <summary>
    /// The server, in a container like a Unity game's (<see cref="LaunchRules.Server"/>), reachable from this machine only.
    /// The project's <c>Saved</c> folder is its own too, so what it keeps is where the game's other sessions find it.
    /// </summary>
    public static ProcessSpec Server(GameProject game, int port, int telemetryPort, string sessionFolder, string registrationsFolder)
    {
        string container = LaunchRules.ServerContainer(game, port);
        return new ProcessSpec("server", "docker", game.Folder,
            [
                "run", "--rm", "--name", container,
                "-p", "127.0.0.1:" + Text(port) + ":" + Text(port) + "/udp", "-p", "127.0.0.1:" + Text(telemetryPort) + ":" + Text(telemetryPort) + "/tcp",
                "--mount", "type=bind,source=" + game.ServerBuildFolder + ",target=/server,readonly",
                "--mount", "type=bind,source=" + SavedFolder(game) + ",target=/user/Saved",
                "--mount", "type=bind,source=" + sessionFolder + ",target=/session",
                "--mount", "type=bind,source=" + registrationsFolder + ",target=/registrations",
                "--mount", "type=volume,source=" + LaunchRules.ServerContainer(game, 0).Replace("-server-0", "-builds", StringComparison.Ordinal) + ",target=/builds",
                LaunchRules.ServerImage, "/bin/sh", "-c", ServerScript, "sh",
                game.ServerExecutableName, game.ProjectName, "-UserDir=/user", "-port=" + Text(port), "-unattended",
                "-abslog=/session/server.log", "-label=server", "-telemetryLogs=/session/server", "-telemetrySessions=/registrations",
                "-telemetryContainer=" + container, "-telemetryPort=" + Text(telemetryPort),
            ],
            Path.Combine(sessionFolder, "server.log"), Windowed: false) { Container = container };
    }

    /// <summary>Where the project keeps saves; it has to be there before Docker mounts it.</summary>
    public static string SavedFolder(GameProject game) => Path.Combine(game.Folder, "Saved");

    public static ProcessSpec Client(GameProject game, int number, int port, LaunchPlan plan, string sessionFolder, WindowRect? window)
    {
        string label = "client" + Text(number);
        string log = Path.Combine(sessionFolder, label + ".log");
        // The address comes straight after the project: the engine takes the first argument without a dash as where to go.
        List<string> arguments = [game.ProjectFile, "127.0.0.1:" + Text(port), "-game", .. Common, "-abslog=" + log, "-label=" + label,
            "-session=" + sessionFolder, "-telemetryLogs=" + Path.Combine(sessionFolder, label)];
        (int width, int height) = LaunchRules.ClientSize(game, plan, window);
        arguments.AddRange(plan.Headless ? Headless : Window(width, height));
        if (plan.Bots)
            arguments.Add("-bot");
        if (plan.LatencyMs > 0)
        {
            // Half on the way out and half on the way in, so the round trip grows by what was asked.
            string incoming = Text(plan.LatencyMs - plan.LatencyMs / 2);
            arguments.AddRange(["-PktLag=" + Text(plan.LatencyMs / 2), "-PktIncomingLagMin=" + incoming, "-PktIncomingLagMax=" + incoming]);
        }
        if (plan.LossPercent > 0)
            arguments.AddRange(["-PktLoss=" + Text(plan.LossPercent), "-PktIncomingLoss=" + Text(plan.LossPercent)]);
        return new ProcessSpec(label, game.Executable, game.Folder, arguments, log, Windowed: !plan.Headless);
    }

    /// <summary>
    /// A game that is driven: with no window and with a mouse and a keyboard that are only its own (<c>-RenderOffScreen</c>), yet drawn as for a player.
    /// </summary>
    /// <param name="port">The server's port on this computer; 0 plays without one.</param>
    public static ProcessSpec Driven(GameProject game, DrivePlan plan, string runFolder, int number = 1, int port = 0)
    {
        string name = DriveRules.PlayerName(number);
        string home = DriveRules.HomeOf(runFolder, plan.Players, number);
        string log = Path.Combine(runFolder, name + ".log");
        // The engine takes the first argument without a dash as where to go, after the project when it is the editor's.
        List<string> arguments = plan.Packaged is null ? [game.ProjectFile] : [];
        if (port > 0)
            arguments.Add("127.0.0.1:" + Text(port));
        if (plan.Packaged is null)
            arguments.Add("-game");
        arguments.AddRange([.. Common, "-UserDir=" + Path.Combine(home, DriveRules.UserName), "-abslog=" + log, "-label=" + name, "-session=" + home,
            "-telemetryLogs=" + Path.Combine(runFolder, name), "-telemetrySessions=" + DriveRules.SessionsFolder(runFolder), "-netwatchrRun=" + home,
            "-saveFolder=" + DriveRules.SavesFolder(home), "-RenderOffScreen", "-ForceRes", .. Window(plan.Width, plan.Height), "-nosound", "-unattended"]);
        arguments.AddRange(DriveRules.ExtraFor(plan, number, runFolder));
        string program = plan.Packaged ?? game.Executable;
        return new ProcessSpec(name, program, plan.Packaged is null ? game.Folder : Path.GetDirectoryName(program)!, arguments, log, Windowed: false) { EndsWithNetWatchr = true, IsUnseen = true };
    }

    /// <summary>Where the server of driven players saves, as it sees it.</summary>
    public const string DrivenServerSaves = "/session/" + DriveRules.Server + "/" + DriveRules.SavesName;

    /// <summary>
    /// The server of driven players: like <see cref="Server"/>, but all it keeps is in the run's folder, never the project's, and it quits
    /// when NetWatchr is gone, since nobody would find one that was left behind. Ending <c>docker run</c> doesn't end its container, but closes its input.
    /// </summary>
    public static ProcessSpec DrivenServer(GameProject game, DrivePlan plan, string runFolder, int port, int telemetryPort)
    {
        string container = LaunchRules.ServerContainers(game).Replace("-server-", "-driven-", StringComparison.Ordinal) + Text(port);
        return new ProcessSpec(DriveRules.Server, "docker", game.Folder,
            [
                "run", "--rm", "-i", "--name", container,
                "-p", "127.0.0.1:" + Text(port) + ":" + Text(port) + "/udp", "-p", "127.0.0.1:" + Text(telemetryPort) + ":" + Text(telemetryPort) + "/tcp",
                "--mount", "type=bind,source=" + game.ServerBuildFolder + ",target=/server,readonly",
                "--mount", "type=bind,source=" + Path.Combine(DriveRules.ServerHome(runFolder), DriveRules.UserName) + ",target=/user",
                "--mount", "type=bind,source=" + runFolder + ",target=/session",
                "--mount", "type=volume,source=" + LaunchRules.ServerContainer(game, 0).Replace("-server-0", "-builds", StringComparison.Ordinal) + ",target=/builds",
                LaunchRules.ServerImage, "/bin/sh", "-c", DrivenServerScript, "sh",
                game.ServerExecutableName, game.ProjectName, "-UserDir=/user", "-port=" + Text(port), "-unattended",
                "-abslog=/session/server.log", "-label=" + DriveRules.Server, "-telemetryLogs=/session/server", "-telemetrySessions=/session/sessions",
                "-telemetryContainer=" + container, "-telemetryPort=" + Text(telemetryPort), "-saveFolder=" + DrivenServerSaves, .. plan.ServerExtra,
            ],
            Path.Combine(runFolder, "server.log"), Windowed: false) { Container = container, EndsWithNetWatchr = true };
    }

    internal static readonly string DrivenServerScript = "exec 3<&0; " + ServerScript.Replace("exec setpriv", "setpriv", StringComparison.Ordinal)
        + " </dev/null & game=$!; trap 'kill $game; wait $game' TERM; { cat <&3 >/dev/null; kill $game 2>/dev/null; } & wait $game";

    /// <summary>Where the program of the packaged development game may be. The one at the top of its folder only starts this one.</summary>
    public static IReadOnlyList<string> PackagedPrograms(GameProject game) =>
        [.. new[] { "Client", "" }.Select(each => Path.Combine(game.PackageFolder(release: false), game.ProjectName, "Binaries", "Win64", game.ProjectName + each + ".exe"))];

    /// <summary>
    /// What a log line shows: a gameplay event (its text after <c>[play] </c>), or an error; null for the engine's
    /// other lines. Unreal writes <c>[time][frame]Category: Verbosity: text</c>.
    /// </summary>
    public static PlayLine? Shown(string line)
    {
        if (LogLine().Match(line) is not { Success: true } match)
            return null;
        string text = match.Groups["text"].Value;
        if (match.Groups["verbosity"].Value is "Error" or "Fatal")
            return new PlayLine(match.Groups["category"].Value + ": " + text, Problem: true);
        return text.StartsWith(PlayRules.PlayPrefix, StringComparison.Ordinal) ? new PlayLine(text[PlayRules.PlayPrefix.Length..], Problem: false) : null;
    }

    /// <summary>
    /// What every process of a game starts with: the editor's own Python and AI tool server left out
    /// (the engine that runs the game is the editor's, and starts them otherwise; each tool server wants the same port).
    /// The same engine asks its build tool which platforms it has, and can't start or quit until that answers: as long as any other game is
    /// being built. <c>-Multiprocess</c> is how Unreal leaves that out; the second word keeps the game's settings writable.
    /// </summary>
    private static string[] Common => ["-nosplash", "-DisablePython", "-Multiprocess", "-MultiprocessSaveConfig",
        "-ini:EditorPerProjectUserSettings:[/Script/ModelContextProtocol.ModelContextProtocolSettings]:bAutoStartServer=False"];

    private static string[] Headless => ["-nullrhi", "-nosound", "-unattended"];

    private static string[] Window(int width, int height) => ["-windowed", "-ResX=" + Text(width), "-ResY=" + Text(height)];

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?:\[[\d.:-]+\]\[\s*\d+\])?(?<category>Log\w+): (?:(?<verbosity>Fatal|Error|Warning|Display|Verbose|VeryVerbose): )?(?<text>.*)$")]
    private static partial Regex LogLine();
}
