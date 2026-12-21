using System.Globalization;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Checks;

/// <summary>One process of a checked session: what it logged (its split logs) and the errors in its Unity log.</summary>
/// <param name="Label">server, client1, client2...</param>
/// <param name="Events">Its play and connection events, in order.</param>
/// <param name="Problems">Unity's warnings and errors it reported (problems.jsonl).</param>
/// <param name="LogErrors">Error lines found in its Unity log (an exception's own line, or [Error]).</param>
/// <param name="SplitLogs">Which split logs it wrote, with their sizes (file name to bytes).</param>
/// <param name="Commands">Its commands.jsonl lines, parsed.</param>
public sealed record CheckedProcess(string Label, IReadOnlyList<GameEvent> Events, IReadOnlyList<Problem> Problems, IReadOnlyList<string> LogErrors,
    IReadOnlyDictionary<string, long> SplitLogs, IReadOnlyList<GameEvent> Commands);

/// <summary>What the live probe found for one process while the session ran.</summary>
public sealed record ProbeFinding(string Label, string Role, int Protocol, int CommandCount, long Samples, CommandResult? Outside, CommandResult? Table);

/// <summary>Everything a check judges: the processes, the probe's findings, and how each process stopped.</summary>
/// <param name="Clients">How many clients the session had.</param>
/// <param name="Probe">The probe's findings, or null for a saved session (rules 7 and 8's command part are skipped then).</param>
/// <param name="Stops">How each process stopped (quit, exited, killed), when this check stopped them.</param>
/// <param name="LeftRegistered">Processes still registered after the session.</param>
/// <param name="Notes">What's known of each process as the session ended (<see cref="ProcessNote"/>), by label; added to a
/// client's "never got its own player". Null for a saved session.</param>
/// <param name="Rules">The gameplay rules the game turned on (<see cref="NetworkCheck.OptionalRules"/>, from its
/// <c>netwatchr.json</c>); null runs every rule.</param>
public sealed record CheckInput(int Clients, IReadOnlyList<CheckedProcess> Processes, IReadOnlyList<ProbeFinding>? Probe,
    IReadOnlyList<(string Label, string Outcome)>? Stops, IReadOnlyList<int> LeftRegistered,
    IReadOnlyDictionary<string, string>? Notes = null, IReadOnlySet<string>? Rules = null);

/// <summary>
/// The network check: a server and bot clients, their logs and live telemetry checked against each other. The same
/// eight rules the Odd Acre template's <c>net-check.ps1</c> applied, in C# (NetWatchr M5), and two since, for CI and for Claude:
/// <list type="number">
/// <item>No errors: nothing Unity logged as an error or exception, in any process.</item>
/// <item>Everyone joined: every client got its own player and saw every player.</item>
/// <item>Same world: every node the server placed, every client shows in the same place.</item>
/// <item>Actions confirmed: every client had actions confirmed by the server.</item>
/// <item>Own inventory: every count the server granted a player (the last excepted), its client saw; and a client never
/// shows a count the server didn't grant its player.</item>
/// <item>No flip-flops: nothing shown falling comes back within a second.</item>
/// <item>NetWatchr's view: every process answered on its telemetry with protocol 1, its command table and samples; a
/// command outside the table was refused; stats.clear ran (from a client through its player, and on the server
/// itself); and every process quit when asked and unregistered.</item>
/// <item>Split logs: every process wrote its session.json, play, connections and metrics logs; the server's commands log
/// shows stats.clear run.</item>
/// <item>Own belongings (games that send belongings snapshots): every snapshot a client took holds
/// what the server sent its player (the same fingerprint for the same version), and it took the server's last one
/// (unless that was sent in the session's last second).</item>
/// <item>Bound items stay their owner's: a Bound item dropped on the ground is shown to no client
/// but its owner's (Matt: like Diablo 4, only the owner sees it).</item>
/// <item>Others see swings (games that log <c>swing.shown</c>): every swing the server saw a player
/// start, every other client saw (<c>swing.seen</c>, the same player and count), unless it started before that client
/// knew the player (<c>swings.known</c>) or in the session's last second.</item>
/// </list>
/// Rules 1, 2, 7 and 8 hold for every Odd Acre networked game and always run. The others judge one kind of game's
/// gameplay (gathering, inventories, belongings, swings), so a game turns them on by name in its <c>netwatchr.json</c>
/// (<see cref="OptionalRules"/>; 0.18.0): a different kind of game isn't failed for events it never logs.
/// </summary>
public static class NetworkCheck
{
    /// <summary>The gameplay rules a game can turn on, by the name its manifest uses, with what each checks.</summary>
    public static IReadOnlyDictionary<string, string> OptionalRules { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["same-world"] = "3. every node the server placed (node.placed), every client shows in the same place (node.shown)",
        ["confirmed"] = "4. every client had actions confirmed by the server (*.confirmed)",
        ["own-inventory"] = "5. every count the server granted a player (inventory.granted), its client saw (inventory.changed)",
        ["no-flip-flops"] = "6. nothing shown falling (node.fell) comes back within a second (node.regrown)",
        ["own-belongings"] = "9. every belongings snapshot a client took (belongings.received) is what the server sent (belongings.sent)",
        ["bound-items"] = "10. a Bound item dropped (item.dropped) is shown (ground.shown) to its owner's client only",
        ["others-see-swings"] = "11. every swing the server saw (swing.shown), every other client saw (swing.seen)",
    };

    public static IReadOnlyList<string> Failures(CheckInput input)
    {
        var failures = new List<string>();
        bool On(string rule) => input.Rules is null || input.Rules.Contains(rule);
        CheckedProcess? server = input.Processes.FirstOrDefault(p => p.Label == "server");
        List<string> clients = Enumerable.Range(1, input.Clients).Select(n => "client" + Text(n)).ToList();
        CheckedProcess? Process(string label) => input.Processes.FirstOrDefault(p => p.Label == label);

        // 1. No errors.
        foreach (CheckedProcess process in input.Processes)
        {
            foreach (string error in process.LogErrors.Take(3))
                failures.Add("errors: " + process.Label + ": " + error);
            foreach (Problem problem in process.Problems.Where(p => p.Kind is "error" or "exception" or "assert").Take(3))
                failures.Add("errors: " + process.Label + ": " + FirstLine(problem.Text));
        }

        // 2. Everyone joined, and saw everyone.
        var owners = new Dictionary<string, string>();
        foreach (string label in clients)
        {
            CheckedProcess? client = Process(label);
            if (client?.Events.FirstOrDefault(e => e.Name == "net.localPlayer") is not { } local)
            {
                failures.Add("joined: " + label + " never got its own player"
                    + (input.Notes is not null && input.Notes.TryGetValue(label, out string? note) ? " (" + note + ")" : ""));
                continue;
            }
            owners[label] = local.Field("owner") ?? "";
            int seen = client.Events.Where(e => e.Name == "net.player").Select(e => Int(e.Field("players"))).DefaultIfEmpty(0).Max();
            if (seen < input.Clients)
                failures.Add("joined: " + label + " saw at most " + Text(seen) + " of " + Text(input.Clients) + " players");
        }

        // 3. Same world.
        Dictionary<string, GameEvent> placed = (On("same-world") ? server?.Events ?? [] : []).Where(e => e.Name == "node.placed")
            .GroupBy(e => e.Field("id") ?? "").ToDictionary(g => g.Key, g => g.Last());
        foreach (string label in clients)
        {
            Dictionary<string, GameEvent> shown = (Process(label)?.Events ?? []).Where(e => e.Name == "node.shown")
                .GroupBy(e => e.Field("id") ?? "").ToDictionary(g => g.Key, g => g.Last());
            foreach ((string id, GameEvent at) in placed)
            {
                if (!shown.TryGetValue(id, out GameEvent? there))
                {
                    failures.Add("same world: " + label + " never showed node " + id);
                    continue;
                }
                double dx = Number(at.Field("x")) - Number(there.Field("x"));
                double dz = Number(at.Field("z")) - Number(there.Field("z"));
                double off = Math.Sqrt(dx * dx + dz * dz);
                if (off > 0.05)
                    failures.Add(F($"same world: {label} shows node {id} {off:0.00} m from where the server put it"));
            }
        }

        // 4. Actions confirmed.
        foreach (string label in On("confirmed") ? clients : [])
        {
            if (!(Process(label)?.Events ?? []).Any(e => e.Name.EndsWith(".confirmed", StringComparison.Ordinal)))
                failures.Add("confirmed: " + label + " had no action confirmed by the server");
        }

        // 5. Own inventory.
        foreach (string label in On("own-inventory") ? clients : [])
        {
            if (!owners.TryGetValue(label, out string? owner))
                continue;
            List<GameEvent> granted = (server?.Events ?? []).Where(e => e.Name == "inventory.granted" && e.Field("player") == owner).ToList();
            List<GameEvent> changed = (Process(label)?.Events ?? []).Where(e => e.Name == "inventory.changed").ToList();
            foreach (string item in granted.Select(e => e.Field("item") ?? "").Distinct())
            {
                List<string> serverCounts = granted.Where(e => e.Field("item") == item).Select(e => e.Field("count") ?? "").ToList();
                HashSet<string> clientCounts = changed.Where(e => e.Field("item") == item).Select(e => e.Field("count") ?? "").ToHashSet();
                foreach (string count in serverCounts.SkipLast(1).Where(c => !clientCounts.Contains(c)))
                    failures.Add("own inventory: the server granted player " + owner + " " + count + " " + item + ", and " + label + " never showed it");
            }
            foreach (GameEvent shownChange in changed)
            {
                string item = shownChange.Field("item") ?? "";
                string count = shownChange.Field("count") ?? "";
                if (count != "0" && !granted.Any(e => e.Field("item") == item && e.Field("count") == count))
                    failures.Add("own inventory: " + label + " showed " + count + " " + item + ", a count the server never granted its player");
            }
        }

        // 6. No flip-flops.
        foreach (string label in On("no-flip-flops") ? clients : [])
        {
            List<GameEvent> events = (Process(label)?.Events ?? []).ToList();
            foreach (GameEvent fell in events.Where(e => e.Name == "node.fell"))
            {
                GameEvent? back = events.FirstOrDefault(e => e.Name == "node.regrown" && e.Field("id") == fell.Field("id")
                    && e.Seconds >= fell.Seconds && e.Seconds - fell.Seconds < 1);
                if (back is not null)
                    failures.Add(F($"flip-flop: {label} showed node {fell.Field("id")} fall and come back {back.Seconds - fell.Seconds:0.00} s later"));
            }
        }

        // 7. NetWatchr's view.
        List<string> labels = ["server", .. clients];
        if (input.Probe is { } probe)
        {
            foreach (string label in labels)
            {
                if (probe.FirstOrDefault(f => f.Label == label) is not { } finding)
                {
                    failures.Add("telemetry: " + label + " never registered");
                    continue;
                }
                if (finding.Protocol != TelemetryMessage.Protocol)
                    failures.Add("telemetry: " + label + " said no hello with protocol 1 (got " + Text(finding.Protocol) + ")");
                if (finding.CommandCount == 0)
                    failures.Add("telemetry: " + label + " offered no command table");
                if (finding.Samples < 4)
                    failures.Add("telemetry: " + label + " sent " + finding.Samples.ToString(CultureInfo.InvariantCulture) + " samples (four a second expected)");
                if (finding.Outside is not { Ran: false, Message: "not in the command table" })
                    failures.Add("telemetry: " + label + " didn't refuse a command outside its table");
                if (finding.Table is not { Ran: true })
                    failures.Add("telemetry: " + label + " didn't run stats.clear " + (label == "server" ? "itself" : "through its player"));
            }
        }
        foreach ((string label, string outcome) in input.Stops ?? [])
        {
            if (outcome is not ("quit" or "exited"))
                failures.Add("telemetry: " + label + " " + outcome + " (it didn't quit when asked with app.quit)");
        }
        foreach (int pid in input.LeftRegistered)
            failures.Add("telemetry: process " + Text(pid) + " was still registered after the session (it didn't unregister)");

        // 8. Split logs.
        foreach (string label in labels)
        {
            CheckedProcess? process = Process(label);
            foreach (string file in new[] { "session.json", "play.jsonl", "connections.jsonl", "metrics.jsonl" })
            {
                if (process is null || !process.SplitLogs.TryGetValue(file, out long bytes) || bytes == 0)
                    failures.Add("split logs: " + label + " wrote no " + file);
            }
        }
        if (input.Probe is not null && !(server?.Commands ?? []).Any(e => e.Name == "command.run" && e.Field("name") == "stats.clear"))
            failures.Add("split logs: the server's commands.jsonl doesn't show stats.clear run");

        // 9. Own belongings.
        double serverEnd = (server?.Events ?? []).Select(e => e.Seconds).DefaultIfEmpty(0).Max();
        foreach (string label in On("own-belongings") ? clients : [])
        {
            if (!owners.TryGetValue(label, out string? owner))
                continue;
            List<GameEvent> sent = (server?.Events ?? []).Where(e => e.Name == "belongings.sent" && e.Field("player") == owner).ToList();
            if (sent.Count == 0)
                continue;
            List<GameEvent> taken = (Process(label)?.Events ?? []).Where(e => e.Name == "belongings.received").ToList();
            foreach (GameEvent took in taken)
            {
                string version = took.Field("version") ?? "";
                GameEvent? match = sent.LastOrDefault(e => e.Field("version") == version);
                if (match is null)
                    failures.Add("own belongings: " + label + " took snapshot " + version + ", which the server never sent player " + owner);
                else if (match.Field("fingerprint") != took.Field("fingerprint"))
                    failures.Add("own belongings: " + label + " holds snapshot " + version + " as " + took.Field("fingerprint") + ", and the server sent "
                        + match.Field("fingerprint"));
            }
            GameEvent last = sent.Last();
            // A snapshot that went out as the player left can't be taken: the answer to their last request, sent the same
            // moment the server saw them go (Linux runner, 2026-12-15: client1 quit, its unequip's snapshot crossed it).
            bool leaving = (server?.Events ?? []).Any(e => e.Name == "net.playerLeft" && e.Field("owner") == owner
                && e.Seconds >= last.Seconds && e.Seconds - last.Seconds < 1);
            if (serverEnd - last.Seconds >= 1 && !leaving && !taken.Any(e => e.Field("version") == last.Field("version")))
                failures.Add("own belongings: the server sent player " + owner + " snapshot " + last.Field("version") + ", and " + label + " never took it");
        }

        // 10. Bound items stay their owner's.
        Dictionary<string, string> boundDrops = (On("bound-items") ? server?.Events ?? [] : []).Where(e => e.Name == "item.dropped" && e.Field("bound") == "true")
            .GroupBy(e => e.Field("ground") ?? "").ToDictionary(g => g.Key, g => g.Last().Field("player") ?? "");
        foreach (string label in clients)
        {
            if (!owners.TryGetValue(label, out string? owner))
                continue;
            foreach (string ground in (Process(label)?.Events ?? []).Where(e => e.Name == "ground.shown").Select(e => e.Field("ground") ?? "").Distinct())
            {
                if (boundDrops.TryGetValue(ground, out string? whose) && whose != owner)
                    failures.Add("bound items: " + label + " was shown player " + whose + "'s Bound item (ground " + ground + ")");
            }
        }
        // 11. Others see swings.
        List<GameEvent> swingsShown = (On("others-see-swings") ? server?.Events ?? [] : []).Where(e => e.Name == "swing.shown" && serverEnd - e.Seconds >= 1).ToList();
        foreach (string label in clients)
        {
            if (!owners.TryGetValue(label, out string? owner) || Process(label) is not { } client)
                continue;
            HashSet<(string, string)> seen = client.Events.Where(e => e.Name == "swing.seen")
                .Select(e => (e.Field("player") ?? "", e.Field("n") ?? "")).ToHashSet();
            Dictionary<string, int> known = client.Events.Where(e => e.Name == "swings.known")
                .GroupBy(e => e.Field("player") ?? "").ToDictionary(g => g.Key, g => Int(g.First().Field("n")));
            foreach (GameEvent swing in swingsShown.Where(e => e.Field("player") != owner))
            {
                string player = swing.Field("player") ?? "";
                string n = swing.Field("n") ?? "";
                if (!known.TryGetValue(player, out int before) || Int(n) <= before)
                    continue;
                if (!seen.Contains((player, n)))
                    failures.Add("others see swings: player " + player + "'s swing " + n + " (" + F($"{swing.Seconds:0.0}") + " s) never showed on " + label);
            }
        }
        return failures;
    }

    /// <summary>A line for the summary: events, actions confirmed, nodes placed (where that rule runs), and the rules run.</summary>
    public static string Summary(CheckInput input)
    {
        int events = input.Processes.Sum(p => p.Events.Count);
        int confirmed = input.Processes.Sum(p => p.Events.Count(e => e.Name.EndsWith(".confirmed", StringComparison.Ordinal)));
        int placed = input.Processes.Where(p => p.Label == "server").SelectMany(p => p.Events).Count(e => e.Name == "node.placed");
        IEnumerable<string> gameplay = input.Rules ?? OptionalRules.Keys;
        string rules = gameplay.Any() ? "gameplay rules: " + string.Join(", ", gameplay.Order(StringComparer.Ordinal)) : "generic rules only";
        bool nodes = input.Rules is null || input.Rules.Contains("same-world");
        return F($"{events} events; {confirmed} actions confirmed") + (nodes ? F($"; {placed} nodes placed") : "") + "; " + rules;
    }

    private static int Int(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

    private static double Number(string? text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;

    private static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
