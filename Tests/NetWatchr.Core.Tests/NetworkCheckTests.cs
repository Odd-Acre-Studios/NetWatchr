using NetWatchr.Core.Checks;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Tests;

/// <summary>
/// The network check's rules, each proven by breaking one thing in an otherwise clean session (as net-check.ps1's rules
/// were proven by injecting each fault): a check that passes everything is indistinguishable from one that checks
/// nothing.
/// </summary>
public sealed class NetworkCheckTests
{
    private static GameEvent Event(string name, double seconds, params (string Key, string Value)[] fields) =>
        new(seconds, name, fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)).ToList());

    private static readonly IReadOnlyDictionary<string, long> AllLogs =
        new Dictionary<string, long> { ["session.json"] = 1, ["play.jsonl"] = 1, ["connections.jsonl"] = 1, ["metrics.jsonl"] = 1 };

    private static CheckedProcess Server(params GameEvent[] extra) => new("server",
        [Event("node.placed", 1, ("id", "1"), ("x", "10.99"), ("z", "4.9")), Event("inventory.granted", 5, ("player", "1"), ("item", "item.log"), ("count", "2")),
            Event("inventory.granted", 6, ("player", "1"), ("item", "item.log"), ("count", "4")), .. extra],
        [], [], AllLogs, [Event("command.run", 3, ("player", "0"), ("name", "stats.clear"))]);

    private static CheckedProcess Client(string label, string owner, params GameEvent[] extra) => new(label,
        [Event("net.localPlayer", 1, ("owner", owner)), Event("net.player", 1, ("players", "2")), Event("node.shown", 2, ("id", "1"), ("x", "10.99"), ("z", "4.9")),
            Event("swing.confirmed", 4, ("ms", "56")), Event("inventory.changed", 5, ("item", "item.log"), ("count", owner == "1" ? "2" : "0")), .. extra],
        [], [], AllLogs, []);

    private static ProbeFinding Found(string label, string role) =>
        new(label, role, 1, 9, 120, new CommandResult(1, "probe-outside", "world.delete", false, "not in the command table"),
            new CommandResult(2, "nw-1", "stats.clear", true, "ran"));

    private static CheckInput Clean() => new(2, [Server(), Client("client1", "1"), Client("client2", "2")],
        [Found("server", "server"), Found("client1", "client"), Found("client2", "client")],
        [("client1", "quit"), ("client2", "quit"), ("server", "quit")], []);

    [Fact]
    public void ACleanSessionPasses()
    {
        NetworkCheck.Failures(Clean()).Should().BeEmpty();
        NetworkCheck.Summary(Clean()).Should().Be("13 events; 2 actions confirmed; 1 nodes placed; gameplay rules: bound-items, confirmed, no-flip-flops, "
            + "others-see-swings, own-belongings, own-inventory, same-world");
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> a different kind of game is failed for gameplay events it never logs (no actions
    /// confirmed, no nodes), or a game that turned a rule on in its netwatchr.json isn't held to it (0.18.0).
    /// </summary>
    [Fact]
    public void GameplayRulesRunOnlyWhenTheGameTurnsThemOn()
    {
        CheckedProcess Quiet(string label, string owner) => new(label, [Event("net.localPlayer", 1, ("owner", owner)), Event("net.player", 1, ("players", "2"))],
            [], [], AllLogs, []);
        CheckedProcess server = new("server", [Event("node.placed", 1, ("id", "1"), ("x", "1"), ("z", "1"))], [], [], AllLogs,
            [Event("command.run", 3, ("player", "0"), ("name", "stats.clear"))]);
        CheckInput other = Clean() with { Processes = [server, Quiet("client1", "1"), Quiet("client2", "2")], Rules = new HashSet<string>() };
        NetworkCheck.Failures(other).Should().BeEmpty("only the generic rules run for a game that turned on none");
        NetworkCheck.Summary(other).Should().Be("5 events; 0 actions confirmed; generic rules only");

        CheckInput confirmed = other with { Rules = new HashSet<string> { "confirmed" } };
        NetworkCheck.Failures(confirmed).Should().Equal("confirmed: client1 had no action confirmed by the server",
            "confirmed: client2 had no action confirmed by the server");
        NetworkCheck.Failures(other with { Rules = new HashSet<string> { "same-world" } }).Should().Contain("same world: client1 never showed node 1");
    }

    [Fact]
    public void AnErrorAnywhereFails()
    {
        CheckInput input = Clean() with { Processes = [Server() with { LogErrors = ["NullReferenceException: x"] }, Client("client1", "1"), Client("client2", "2")] };
        NetworkCheck.Failures(input).Should().Equal("errors: server: NullReferenceException: x");
        CheckInput reported = Clean() with { Processes = [Server(), Client("client1", "1") with { Problems = [new Problem(3, "exception", "Boom\nat x")] }, Client("client2", "2")] };
        NetworkCheck.Failures(reported).Should().Equal("errors: client1: Boom");
    }

    [Fact]
    public void AClientThatNeverJoinedOrSawEveryoneFails()
    {
        CheckedProcess lonely = Client("client2", "2") with { Events = [Event("net.player", 1, ("players", "1"))] };
        NetworkCheck.Failures(Clean() with { Processes = [Server(), Client("client1", "1"), lonely] })
            .Should().Contain("joined: client2 never got its own player");
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> a client that never joined says nothing of why (a CI run, 2026-12-16:
    /// client1 left no log at all).
    /// </summary>
    [Fact]
    public void AClientThatNeverJoinedSaysHowItEndedAndWhatItPrinted()
    {
        string note = ProcessNote.Describe(true, 125, false, ["docker: Error response from daemon: port is already allocated.", "", "second"]);
        note.Should().Be("it exited early, exit code 125; it wrote no Unity log; it printed: docker: Error response from daemon: port is already allocated. | second");
        CheckedProcess lonely = Client("client2", "2") with { Events = [] };
        NetworkCheck.Failures(Clean() with { Processes = [Server(), Client("client1", "1"), lonely], Notes = new Dictionary<string, string> { ["client2"] = note } })
            .Should().Contain("joined: client2 never got its own player (" + note + ")");
        ProcessNote.Describe(false, null, true, []).Should().Be("it was still running; it wrote its Unity log; it printed nothing");
    }

    [Fact]
    public void ANodeElsewhereOrMissingFails()
    {
        CheckedProcess moved = Client("client1", "1");
        moved = moved with { Events = moved.Events.Select(e => e.Name == "node.shown" ? Event("node.shown", 2, ("id", "1"), ("x", "13.99"), ("z", "4.9")) : e).ToList() };
        NetworkCheck.Failures(Clean() with { Processes = [Server(), moved, Client("client2", "2")] })
            .Should().Equal("same world: client1 shows node 1 3.00 m from where the server put it");
    }

    [Fact]
    public void AClientWithNothingConfirmedFails()
    {
        CheckedProcess idle = Client("client2", "2");
        idle = idle with { Events = idle.Events.Where(e => e.Name != "swing.confirmed").ToList() };
        NetworkCheck.Failures(Clean() with { Processes = [Server(), Client("client1", "1"), idle] })
            .Should().Equal("confirmed: client2 had no action confirmed by the server");
    }

    [Fact]
    public void ACountNeverGrantedOrNeverShownFails()
    {
        CheckedProcess wrong = Client("client1", "1", Event("inventory.changed", 7, ("item", "item.log"), ("count", "9")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(), wrong, Client("client2", "2")] })
            .Should().Equal("own inventory: client1 showed 9 item.log, a count the server never granted its player");

        CheckedProcess missed = Client("client1", "1");
        missed = missed with { Events = missed.Events.Where(e => e.Name != "inventory.changed").ToList() };
        NetworkCheck.Failures(Clean() with { Processes = [Server(), missed, Client("client2", "2")] })
            .Should().Equal("own inventory: the server granted player 1 2 item.log, and client1 never showed it");
    }

    [Fact]
    public void AFallUndoneWithinASecondFails()
    {
        CheckedProcess flipped = Client("client1", "1", Event("node.fell", 10, ("id", "1")), Event("node.regrown", 10.1, ("id", "1")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(), flipped, Client("client2", "2")] })
            .Should().Equal("flip-flop: client1 showed node 1 fall and come back 0.10 s later");
    }

    [Fact]
    public void TelemetryThatDidntAnswerOrRefuseOrQuitFails()
    {
        CheckInput input = Clean() with
        {
            Probe = [Found("server", "server") with { Table = new CommandResult(2, "nw-1", "stats.clear", false, "no player") },
                Found("client1", "client") with { Outside = null, Samples = 2 }],
            Stops = [("client1", "quit"), ("client2", "killed"), ("server", "quit")],
            LeftRegistered = [4242],
        };
        NetworkCheck.Failures(input).Should().BeEquivalentTo(
            "telemetry: server didn't run stats.clear itself",
            "telemetry: client1 sent 2 samples (four a second expected)",
            "telemetry: client1 didn't refuse a command outside its table",
            "telemetry: client2 never registered",
            "telemetry: client2 killed (it didn't quit when asked with app.quit)",
            "telemetry: process 4242 was still registered after the session (it didn't unregister)");
    }

    [Fact]
    public void MissingSplitLogsFailAndASavedSessionSkipsTheLiveRule()
    {
        CheckedProcess bare = Client("client2", "2") with { SplitLogs = new Dictionary<string, long> { ["play.jsonl"] = 0 } };
        CheckInput saved = Clean() with { Processes = [Server() with { Commands = [] }, Client("client1", "1"), bare], Probe = null, Stops = null };
        NetworkCheck.Failures(saved).Should().BeEquivalentTo(
            "split logs: client2 wrote no session.json", "split logs: client2 wrote no play.jsonl",
            "split logs: client2 wrote no connections.jsonl", "split logs: client2 wrote no metrics.jsonl");
    }

    [Fact]
    public void ASnapshotThatDiffersFromTheServersOrNeverArrivedFails()
    {
        GameEvent[] sent = [Event("belongings.sent", 2, ("player", "1"), ("version", "1"), ("fingerprint", "aa")),
            Event("belongings.sent", 5, ("player", "1"), ("version", "2"), ("fingerprint", "bb")), Event("session.tick", 9)];
        CheckedProcess held = Client("client1", "1", Event("belongings.received", 2, ("version", "1"), ("fingerprint", "aa")),
            Event("belongings.received", 5, ("version", "2"), ("fingerprint", "bb")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(sent), held, Client("client2", "2")] }).Should().BeEmpty();

        CheckedProcess wrong = Client("client1", "1", Event("belongings.received", 2, ("version", "1"), ("fingerprint", "aa")),
            Event("belongings.received", 5, ("version", "2"), ("fingerprint", "cc")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(sent), wrong, Client("client2", "2")] })
            .Should().Equal("own belongings: client1 holds snapshot 2 as cc, and the server sent bb");

        CheckedProcess behind = Client("client1", "1", Event("belongings.received", 2, ("version", "1"), ("fingerprint", "aa")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(sent), behind, Client("client2", "2")] })
            .Should().Equal("own belongings: the server sent player 1 snapshot 2, and client1 never took it");

        GameEvent[] late = [sent[0], Event("belongings.sent", 8.5, ("player", "1"), ("version", "2"), ("fingerprint", "bb")), sent[2]];
        NetworkCheck.Failures(Clean() with { Processes = [Server(late), behind, Client("client2", "2")] })
            .Should().BeEmpty("a snapshot sent in the session's last second may still be on its way");

        GameEvent[] left = [sent[0], sent[1], Event("net.playerLeft", 5.1, ("owner", "1")), sent[2]];
        NetworkCheck.Failures(Clean() with { Processes = [Server(left), behind, Client("client2", "2")] })
            .Should().BeEmpty("a snapshot sent as its player left (the answer to their last request) can't be taken");
        GameEvent[] leftLater = [sent[0], sent[1], Event("net.playerLeft", 7, ("owner", "1")), sent[2]];
        NetworkCheck.Failures(Clean() with { Processes = [Server(leftLater), behind, Client("client2", "2")] })
            .Should().Equal(["own belongings: the server sent player 1 snapshot 2, and client1 never took it"], "two seconds was time to take it");
    }

    [Fact]
    public void ABoundItemShownToAnyoneButItsOwnerFails()
    {
        GameEvent[] drops = [Event("item.dropped", 3, ("player", "1"), ("ground", "7"), ("bound", "true")),
            Event("item.dropped", 4, ("player", "1"), ("ground", "8"), ("bound", "false"))];
        CheckedProcess owner = Client("client1", "1", Event("ground.shown", 3, ("ground", "7")), Event("ground.shown", 4, ("ground", "8")));
        CheckedProcess other = Client("client2", "2", Event("ground.shown", 4, ("ground", "8")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(drops), owner, other] }).Should().BeEmpty("the owner sees both; the other only the free one");

        CheckedProcess peeking = Client("client2", "2", Event("ground.shown", 3, ("ground", "7")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(drops), owner, peeking] })
            .Should().Equal("bound items: client2 was shown player 1's Bound item (ground 7)");
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> a player's swings don't show in the other windows, or the check fails a client
    /// that met the player after the swing, or a swing in the session's last second.
    /// </summary>
    [Fact]
    public void ASwingNotShownToAnotherClientFails()
    {
        GameEvent[] swings = [Event("swing.shown", 3, ("player", "1"), ("n", "1")), Event("swing.shown", 4, ("player", "1"), ("n", "2")),
            Event("swing.shown", 6.5, ("player", "1"), ("n", "3"))];
        CheckedProcess swinger = Client("client1", "1");
        CheckedProcess watcher = Client("client2", "2", Event("swings.known", 2, ("player", "1"), ("n", "0")),
            Event("swing.seen", 3.1, ("player", "1"), ("n", "1")), Event("swing.seen", 4.1, ("player", "1"), ("n", "2")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(swings), swinger, watcher] })
            .Should().BeEmpty("the third swing came in the session's last second; the swinger's own client isn't judged");

        CheckedProcess missed = Client("client2", "2", Event("swings.known", 2, ("player", "1"), ("n", "0")), Event("swing.seen", 3.1, ("player", "1"), ("n", "1")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(swings), swinger, missed] })
            .Should().Equal("others see swings: player 1's swing 2 (4.0 s) never showed on client2");

        CheckedProcess late = Client("client2", "2", Event("swings.known", 4.5, ("player", "1"), ("n", "2")));
        NetworkCheck.Failures(Clean() with { Processes = [Server(swings), swinger, late] })
            .Should().BeEmpty("client2 met player 1 after their second swing");
    }
}
