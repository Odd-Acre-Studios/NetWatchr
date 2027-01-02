using System.Net;
using System.Net.Sockets;
using System.Text;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Platform.Tests;

public sealed class SessionDirectoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    public SessionDirectoryTests() => Directory.CreateDirectory(_folder);

    private void Register(int pid, int port = 5000, DateTimeOffset? startedUtc = null) =>
        File.WriteAllText(Path.Combine(_folder, pid + ".json"),
            $$"""{"protocol":1,"product":"Example Game","version":"0.1.0","role":"server","label":"server","pid":{{pid}},"logs":"l","port":{{port}}{{(startedUtc is { } at ? ",\"startedUtc\":\"" + at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture) + "\"" : "")}}}""");

    [Fact]
    public void RunningProcessesAreFoundAndDeadOnesAndJunkSkipped()
    {
        int alive = Environment.ProcessId;
        Register(alive);
        Register(int.MaxValue - 7); // no such process: a crash left it behind
        File.WriteAllText(Path.Combine(_folder, "junk.json"), "{");

        var directory = new SessionDirectory(_folder);
        directory.Scan().Select(r => r.ProcessId).Should().Equal(alive);
        directory.IsRegistered(Registration(int.MaxValue - 7)).Should().BeTrue();
        directory.IsAlive(int.MaxValue - 7).Should().BeFalse();
        File.Exists(Path.Combine(_folder, (int.MaxValue - 7) + ".json")).Should().BeTrue("a game's file is never deleted by NetWatchr");
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> NetWatchr crashes when Windows gives a stale registration's process id to a
    /// protected process (2026-12-16: "Access is denied" from the scan took the app down).
    /// </summary>
    [Fact]
    public void ARegistrationWhoseProcessIsProtectedIsSkipped()
    {
        if (!OperatingSystem.IsWindows() || CanInspect(4))
            return; // process 4 is Windows' own System process; elsewhere, or run as an administrator (GitHub's
                    // runners), it can be inspected and there's nothing to deny
        Register(4);
        var directory = new SessionDirectory(_folder);
        FluentActions.Invoking(() => directory.Scan()).Should().NotThrow();
        directory.Scan().Should().BeEmpty("a protected process isn't a game NetWatchr watches");
        directory.IsAlive(4).Should().BeFalse();
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> sessions nobody started. A killed game leaves its file, Windows gives its id to
    /// some other program, and NetWatchr shows that program as the game (2026-12-24: dozens in one morning).
    /// </summary>
    [Fact]
    public void ARegistrationOlderThanTheProcessThatHasItsIdIsSkipped()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        DateTimeOffset began = self.StartTime.ToUniversalTime();
        var directory = new SessionDirectory(_folder);

        Register(self.Id, startedUtc: began.AddHours(-1));
        directory.Scan().Should().BeEmpty("the game that wrote it had the id before this process did");
        Register(self.Id, startedUtc: began.AddSeconds(3));
        directory.Scan().Should().ContainSingle("a game registers once it's running");
    }

    /// <summary>
    /// <b>What breaks if these fail:</b> the network check fails a good game, because a game killed days ago left a file with the number that Windows now gave to
    /// one of this session's processes (2027-01-02: 47824, a container's own command).
    /// </summary>
    [Fact]
    public void AnotherGamesOldFileWithTheSameNumberIsNotThisProcesss()
    {
        DateTimeOffset now = new(2027, 1, 2, 2, 0, 0, TimeSpan.Zero);
        Register(47824, startedUtc: now.AddDays(-2));
        var directory = new SessionDirectory(_folder);
        directory.IsRegistered(Registration(47824) with { StartedUtc = now }).Should().BeFalse();
        directory.IsRegistered(Registration(47824) with { StartedUtc = now.AddDays(-2) }).Should().BeTrue("that game did leave it");
    }

    [Fact]
    public void AStoppedContainerIsLookedForByItsOwnNameAndNotItsCommandsNumber()
    {
        Register(47824);
        var directory = new SessionDirectory(_folder, new ContainerRegistry());
        SessionRegistration server = Registration(47824) with { Container = "server-1" };
        directory.IsRegistered(server).Should().BeFalse();
        File.Move(Path.Combine(_folder, "47824.json"), Path.Combine(_folder, "server-1.json"));
        directory.IsRegistered(server).Should().BeTrue("it didn't clean up");
    }

    private static SessionRegistration Registration(int processId) => new(1, processId, 5000, "Game", "0.1.0", "server", null, "");

    private static bool CanInspect(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            _ = process.HasExited;
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [Fact]
    public void NoFolderYetMeansNoSessions() => new SessionDirectory(Path.Combine(_folder, "none")).Scan().Should().BeEmpty();

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}

public sealed class TcpTelemetryConnectorTests
{
    [Fact]
    public async Task ItReadsLinesSendsAndNoticesTheGameStopping()
    {
        using var game = new TcpListener(IPAddress.Loopback, 0);
        game.Start();
        int port = ((IPEndPoint)game.LocalEndpoint).Port;

        using ITelemetryConnection connection = new TcpTelemetryConnector().Connect(port)!;
        connection.Should().NotBeNull();
        using TcpClient accepted = await game.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        NetworkStream stream = accepted.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes("{\"type\":\"hello\"}\n{\"type\":\"sample\"}\n"), TestContext.Current.CancellationToken);

        var lines = new List<string>();
        await Until(() =>
        {
            while (connection.TryRead(out string? line))
                lines.Add(line);
            return lines.Count == 2;
        });
        lines.Should().Equal("{\"type\":\"hello\"}", "{\"type\":\"sample\"}");

        connection.Send("{\"type\":\"command\"}").Should().BeTrue();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        (await reader.ReadLineAsync(TestContext.Current.CancellationToken)).Should().Be("{\"type\":\"command\"}");

        accepted.Close();
        await Until(() => !connection.IsOpen);
    }

    [Fact]
    public void NothingListeningIsNoConnection()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        new TcpTelemetryConnector().Connect(port).Should().BeNull();
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 300 && !done(); i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        done().Should().BeTrue();
    }
}

public sealed class RecordingStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void ARecordingIsAFolderPerProcessAndAFilePerKind()
    {
        var store = new RecordingStore(_root);
        IRecording recording = store.Begin("Example Game", new DateTimeOffset(2026, 12, 13, 3, 4, 5, TimeSpan.Zero));
        Path.GetFileName(recording.Folder).Should().Be("20261213-030405Z-Example_Game");
        recording.Write("client1", "play.jsonl", "{\"a\":1}");
        recording.Write("client1", "play.jsonl", "{\"a\":2}");
        // Read as a viewer does while the session runs: sharing the file with its writer.
        using (var live = new StreamReader(new FileStream(Path.Combine(recording.Folder, "client1", "play.jsonl"), FileMode.Open,
            FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
        {
            live.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(2, "written as it arrives");
        }
        recording.Finish("{}");

        File.Exists(Path.Combine(recording.Folder, "summary.json")).Should().BeTrue();
        store.Begin("Example Game", new DateTimeOffset(2026, 12, 13, 3, 4, 5, TimeSpan.Zero)).Folder.Should().EndWith("-2");
    }

    [Fact]
    public void PruningDeletesTheOldestPastTheLimitButNeverAPinnedOne()
    {
        var store = new RecordingStore(_root);
        var started = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);
        var folders = new List<string>();
        for (int i = 0; i < 53; i++)
        {
            IRecording recording = store.Begin("P", started.AddMinutes(i));
            recording.Finish("{}");
            folders.Add(recording.Folder);
        }
        RecordingStore.Pin(folders[0], pinned: true);

        store.Prune(keep: null).Should().Be(2);
        Directory.Exists(folders[0]).Should().BeTrue("pinned");
        Directory.Exists(folders[1]).Should().BeFalse();
        Directory.Exists(folders[2]).Should().BeFalse();
        Directory.Exists(folders[3]).Should().BeTrue();
        store.List().Should().HaveCount(51);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
