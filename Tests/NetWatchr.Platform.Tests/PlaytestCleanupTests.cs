using Microsoft.Extensions.Time.Testing;

namespace NetWatchr.Platform.Tests;

/// <summary>The playtests folder's limit (2027-01-01: it had grown to 3 GB), and what it must never touch.</summary>
public sealed class PlaytestCleanupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 10, 12, 0, 0, TimeSpan.Zero));

    private string Session(string game, string name, int bytes = 100)
    {
        string folder = Path.Combine(_root, game, name);
        Directory.CreateDirectory(Path.Combine(folder, "shots"));
        File.WriteAllBytes(Path.Combine(folder, "shots", "1.png"), new byte[bytes]);
        return folder;
    }

    private int Prune(long most) => PlaytestCleanup.Prune(_root, _time, most);

    /// <summary><b>What breaks if this fails:</b> multiplayer sessions, which nothing else limits, fill the disk.</summary>
    [Fact]
    public void PastTheLimitTheOldestGoWhicheverGameTheyAreOf()
    {
        string oldest = Session("A", "2027-01-01_10-00-00-net");
        string older = Session("B", "2027-01-02_10-00-00");
        string newer = Session("A", "2027-01-03_10-00-00");
        string newest = Session("B", "2027-01-04_10-00-00-net");
        Prune(400).Should().Be(0, "all of it fits");
        Prune(250).Should().Be(2);
        new[] { oldest, older, newer, newest }.Select(Directory.Exists).Should().Equal(false, false, true, true);
        Directory.GetDirectories(_root, "*.deleting", SearchOption.AllDirectories).Should().BeEmpty();
    }

    /// <summary><b>What breaks if this fails:</b> NetWatchr deletes a game's own test results, a pinned session, or one still running.</summary>
    [Fact]
    public void OnlyOldSessionsAreEverDeleted()
    {
        string own = Session("A", "2026-12-27-weapons");
        string named = Session("A", "plans");
        string log = Path.Combine(_root, "A", "player-headless.log");
        File.WriteAllText(log, "a check");
        string pinned = Session("A", "2026-12-01_10-00-00");
        File.WriteAllText(Path.Combine(pinned, RecordingStore.PinnedMarker), "");
        string today = Session("A", "2027-01-09_12-00-01-net");
        string old = Session("A", "2027-01-09_12-00-00-net");

        Prune(0).Should().Be(1);
        Directory.Exists(old).Should().BeFalse();
        new[] { own, named, pinned, today }.Should().OnlyContain(folder => Directory.Exists(folder));
        File.Exists(log).Should().BeTrue();
    }

    [Fact]
    public void ASessionWithAFileOpenStaysWholeAndGoesTheNextTime()
    {
        if (!OperatingSystem.IsWindows())
            return; // elsewhere an open file doesn't stop its folder from going
        string session = Session("A", "2027-01-01_10-00-00");
        string open = Path.Combine(session, "player.log");
        using (new FileStream(open, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            Prune(0).Should().Be(0);
            File.Exists(Path.Combine(session, "shots", "1.png")).Should().BeTrue("nothing of it was deleted");
        }
        Prune(0).Should().Be(1);
        Directory.Exists(session).Should().BeFalse();
    }

    [Fact]
    public void WhatAnInterruptedCleanupLeftIsFinished()
    {
        string left = Session("A", "2027-01-01_10-00-00-net.deleting");
        string own = Session("A", "notes.deleting");
        Prune(long.MaxValue).Should().Be(0);
        Directory.Exists(left).Should().BeFalse();
        Directory.Exists(own).Should().BeTrue("not a session's");
        PlaytestCleanup.Prune(Path.Combine(_root, "missing")).Should().Be(0);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
