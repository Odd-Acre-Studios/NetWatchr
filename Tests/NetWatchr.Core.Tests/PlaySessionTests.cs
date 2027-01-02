using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary>
/// A single-player session as play.ps1 ran it, in C#: the arguments, the lines shown and saved, the logs kept, and the
/// newest 20 sessions kept. The player and its files are simulated; a real headless start is checked from the CLI.
/// </summary>
public sealed class PlaySessionTests
{
    private static readonly GameProject Game = new("G", "Woodland Game", "Odd Acre Studios", "0.1.4", "6000.7.0f1", Networked: false) { PlaytestsFolder = "P" };
    private static readonly GameProject Networked = Game with { Product = "Example Game", Networked = true };

    /// <summary><b>What breaks if this fails:</b> every run of a fine game ends with errors that are none, or a real one is missed.</summary>
    [Theory]
    [InlineData("Unity.Entities.World:GetOrCreateSystemsAndLogException (Unity.Collections.NativeList`1<Unity.Entities.SystemTypeIndex>,int)", false)]
    [InlineData("UnityEngine.StackTraceUtility:ExtractStringFromExceptionInternal(Object, String&, String&)", false)]
    [InlineData("UnityEngine.Debug:LogError (object)", true)]
    [InlineData("IndexOutOfRangeException: Index was outside the bounds of the array.", true)]
    [InlineData("Error: Cannot create FMOD::Sound instance for clip \"\" (FMOD error: bad file)", true)]
    [InlineData("Script error (SoundPlayer): Update() can not take parameters.", true)]
    [InlineData("  at Moth.Save.ReadError () [0x00000] in Save.cs:3", true)]
    public void AMethodNamedForErrorsIsNoError(string line, bool isShown) => PlayRules.IsShown(line).Should().Be(isShown);

    [Fact]
    public void APlaytestIsA1600By900WindowWithItsSeedAndANetworkedOneGetsEmulation()
    {
        PlayRules.Arguments(Game, new PlayPlan { Seed = 482913 }, null)
            .Should().Equal("-screen-fullscreen", "0", "-screen-width", "1600", "-screen-height", "900", "-seed", "482913");
        PlayRules.Arguments(Game, new PlayPlan { Headless = true }, "h.log").Should().Equal("-batchmode", "-nographics", "-logFile", "h.log");
        PlayRules.Arguments(Game, new PlayPlan { Headless = true }, "h.log", "F").Should().NotContain("-session", "a check isn't a session");
        PlayRules.Arguments(Game, new PlayPlan(), null, "F").Should().StartWith(["-session", "F"]);
        PlayRules.Arguments(Networked, new PlayPlan { Fullscreen = true }, null).Should().ContainInOrder("-screen-fullscreen", "1", "--loadNetworkSimulatorJsonFile");
        PlayRules.BuildFor(Game, Backend.Mono).Should().Be(BuildKind.Release);
        PlayRules.BuildFor(Networked, Backend.Mono).Should().Be(BuildKind.Development, "its F1 latency needs a development build");
        PlayRules.BuildFor(Game, Backend.Il2Cpp).Should().Be(BuildKind.Il2Cpp);
        PlayRules.Executable(Game, Backend.Il2Cpp).Should().Be(Path.Combine("G", "Build", "Win64-IL2CPP", "Woodland Game.exe"));
    }

    [Fact]
    public void TheNewest20SessionsAreKept()
    {
        var names = Enumerable.Range(1, 22).Select(day => $"2026-12-{day:00}_10-00-00.log").ToList();
        PlayRules.ToDelete(names).Should().Equal("2026-12-03_10-00-00.log", "2026-12-02_10-00-00.log", "2026-12-01_10-00-00.log");
    }

    [Fact]
    public async Task GameplayLinesAndProblemsAreShownAndSavedAndTheLogsKept()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 7, 0, 0, TimeSpan.Zero));
        var host = new OneProcess();
        var records = new FakeRecords();
        var shown = new List<PlayLine>();
        var session = new PlaySession(host, records, time);

        Task<PlayResult> running = session.RunAsync(Game, new PlayPlan(), wait: true, new Listed(shown), CancellationToken.None);
        records.Player.Append(time.GetUtcNow(), "Mono path[0] = x\n[play] 1.2 session.started seed=7\nNullReferenceException: boom\n[play] 3.4 node.gath");
        for (int i = 0; i < 5; i++)
            time.Advance(TimeSpan.FromMilliseconds(250));
        records.Player.Append(time.GetUtcNow(), "ered node=3\n");
        host.Process.HasExited = true;
        for (int i = 0; i < 10 && !running.IsCompleted; i++)
            time.Advance(TimeSpan.FromMilliseconds(250));
        PlayResult result = await running;

        shown.Should().Equal(new PlayLine("1.2 session.started seed=7", false), new PlayLine("NullReferenceException: boom", true),
            new PlayLine("3.4 node.gathered node=3", false));
        records.Lines.Should().Equal("1.2 session.started seed=7", "NullReferenceException: boom", "3.4 node.gathered node=3");
        records.Header.Should().StartWith("# Playtest of Woodland Game, started 2026-12-13 07:00:00 UTC");
        records.Stamp.Should().Be("2026-12-13_07-00-00");
        records.Closing.Should().StartWith("# The game closed (exit 0) at ");
        records.Kept.Should().Be((Path.Combine("P", "2026-12-13_07-00-00", "player.log"), (string?)null),
            "the player wrote its log in the session's folder; no background server wrote one");
        result.SessionPath.Should().Be("session.log");
        host.Started!.Arguments.Should().Contain("1600");
        host.Started.Arguments.Should().ContainInConsecutiveOrder(["-session", Path.Combine("P", "2026-12-13_07-00-00")],
            "the game is told its session's folder, to save its own files there (screenshots)");
        host.Started.Arguments.Should().ContainInConsecutiveOrder(["-logFile", Path.Combine("P", "2026-12-13_07-00-00", "player.log")],
            "and writes its log there, so a session's files are in one place while it runs");
    }

    [Fact]
    public async Task AHeadlessCheckOnlyStartsThePlayer()
    {
        var time = new FakeTimeProvider();
        var host = new OneProcess();
        var records = new FakeRecords();
        PlayResult result = await new PlaySession(host, records, time).RunAsync(Game, new PlayPlan { Headless = true }, wait: true, null, CancellationToken.None);
        result.Should().Be(new PlayResult(77, Path.Combine("P", "player-headless.log"), null, null));
        records.Stamp.Should().BeNull("a check isn't a playtest: nothing is saved");
    }

    private sealed class Listed(List<PlayLine> lines) : IProgress<PlayLine>
    {
        public void Report(PlayLine value) => lines.Add(value);
    }

    private sealed class FakeProcess : IGameProcess
    {
        public int Id => 77;
        public bool HasExited { get; set; }
        public int? ExitCode => HasExited ? 0 : null;
        public void Kill() => HasExited = true;
        public void Dispose()
        {
        }
    }

    private sealed class OneProcess : IProcessHost
    {
        public FakeProcess Process { get; } = new();
        public ProcessSpec? Started { get; private set; }

        public IGameProcess Start(ProcessSpec spec)
        {
            Started = spec;
            return Process;
        }

        public void WriteText(string path, string text)
        {
        }

        public int FreeUdpPort() => 7990;

        public int FreeTcpPort() => 0;

        public string? DockerProblem() => null;

        public void KillContainer(string container)
        {
        }

        public bool FileExists(string path) => true;

        public void EnsureFolder(string path)
        {
        }
    }

    /// <summary>A player log being written: text appended as the game would.</summary>
    private sealed class FakeLog : ILogFollower
    {
        private string _text = "";
        private int _read;

        public DateTimeOffset? LastWriteUtc { get; private set; }

        /// <summary>Appends text as the game writes it; a piece without a line end is a line still being written.</summary>
        public void Append(DateTimeOffset at, string text)
        {
            _text += text;
            LastWriteUtc = at;
        }

        public IReadOnlyList<string> ReadNew()
        {
            int end = _text.LastIndexOf('\n') + 1;
            if (end <= _read)
                return [];
            string[] lines = _text[_read..end].TrimEnd('\n').Split('\n');
            _read = end;
            return lines;
        }

        public IReadOnlyList<string> ReadRest()
        {
            List<string> lines = ReadNew().ToList();
            if (_read < _text.Length)
                lines.Add(_text[_read..]);
            _read = _text.Length;
            return lines;
        }
    }

    private sealed class FakeRecords : IPlayRecords
    {
        public FakeLog Player { get; } = new();
        public List<string> Lines { get; } = [];
        public string? Header { get; private set; }
        public string? Stamp { get; private set; }
        public string? Closing { get; private set; }
        public (string Player, string? Server) Kept { get; private set; }

        public string PlayerLog(GameProject game) => "Player.log";

        /// <summary>The player's log: in the session's folder for a watched session, Unity's own place otherwise.</summary>
        public ILogFollower Follow(string path) =>
            path == "Player.log" || path.EndsWith(System.IO.Path.DirectorySeparatorChar + PlayRules.PlayerLogName, StringComparison.Ordinal) ? Player : new FakeLog();

        public IPlayRecord Begin(GameProject game, string stamp, string header)
        {
            Stamp = stamp;
            Header = header;
            return new Record(this);
        }

        public (string Name, string Commit, bool Dirty) Repository(GameProject game) => ("woodland-game", "abc1234", false);

        private sealed class Record(FakeRecords records) : IPlayRecord
        {
            public string Path => "session.log";

            public void Write(string line) => records.Lines.Add(line);

            public void Close(string closingLine, string playerLog, string? serverLog)
            {
                records.Closing = closingLine;
                records.Kept = (playerLog, serverLog);
            }

            public void Dispose()
            {
            }
        }
    }
}
