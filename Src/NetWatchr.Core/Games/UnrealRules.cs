using System.Globalization;
using System.Text.RegularExpressions;

namespace NetWatchr.Core.Games;

/// <summary>
/// The command lines of an Unreal game's processes, and how its log reads: the Unreal side of <see cref="LaunchRules"/>
/// and <see cref="PlayRules"/>. A development build is the project's own modules, run by the installed engine
/// (<c>UnrealEditor -game</c>), which needs no cooking; the dedicated server is the same with <c>-server</c>, a process on
/// this machine (an installed engine can't build a Linux server, so there's no container).
/// </summary>
public static partial class UnrealRules
{
    /// <summary>How long a server gets to load its map and register before the clients start anyway.</summary>
    public static readonly TimeSpan ServerWait = TimeSpan.FromMinutes(3);

    /// <summary>A single-player session. The game starts its own server, which quits once the game has gone.</summary>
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

    public static ProcessSpec Server(GameProject game, int port, string sessionFolder)
    {
        string log = Path.Combine(sessionFolder, "server.log");
        return new ProcessSpec("server", Path.Combine(game.EngineBinaries, "UnrealEditor-Cmd.exe"), game.Folder,
            [game.ProjectFile, "-server", "-port=" + Text(port), "-multihome=127.0.0.1", .. Common, .. Headless, "-abslog=" + log, "-label=server",
                "-telemetryLogs=" + Path.Combine(sessionFolder, "server")],
            log, Windowed: false);
    }

    public static ProcessSpec Client(GameProject game, int number, int port, LaunchPlan plan, string sessionFolder, WindowRect? window)
    {
        string label = "client" + Text(number);
        string log = Path.Combine(sessionFolder, label + ".log");
        // The address comes straight after the project: the engine takes the first argument without a dash as where to go.
        List<string> arguments = [game.ProjectFile, "127.0.0.1:" + Text(port), "-game", .. Common, "-abslog=" + log, "-label=" + label,
            "-session=" + sessionFolder, "-telemetryLogs=" + Path.Combine(sessionFolder, label)];
        arguments.AddRange(plan.Headless ? Headless : Window(window?.Width ?? 960, window?.Height ?? 540));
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
    /// </summary>
    private static string[] Common => ["-nosplash", "-DisablePython",
        "-ini:EditorPerProjectUserSettings:[/Script/ModelContextProtocol.ModelContextProtocolSettings]:bAutoStartServer=False"];

    private static string[] Headless => ["-nullrhi", "-nosound", "-unattended"];

    private static string[] Window(int width, int height) => ["-windowed", "-ResX=" + Text(width), "-ResY=" + Text(height)];

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?:\[[\d.:-]+\]\[\s*\d+\])?(?<category>Log\w+): (?:(?<verbosity>Fatal|Error|Warning|Display|Verbose|VeryVerbose): )?(?<text>.*)$")]
    private static partial Regex LogLine();
}
