using Microsoft.Extensions.Time.Testing;
using NetWatchr.App.Services;

namespace NetWatchr.App.Tests;

/// <summary>
/// <b>What breaks if these fail:</b> NetWatchr stops finding sessions and stopping launched servers without a word
/// (2026-12-15: its DispatcherTimer stopped firing and nothing was logged), or one failed read stops all later ones.
/// </summary>
public sealed class UiPumpTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly List<Action> _posted = [];
    private readonly List<TimeSpan> _stalls = [];

    private UiPump Pump(Action pump) =>
        new(_time, _posted.Add, pump, _stalls.Add, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5));

    private void RunPosted()
    {
        Action[] waiting = [.. _posted];
        _posted.Clear();
        foreach (Action run in waiting)
            run();
    }

    [Fact]
    public void ItPumpsEveryIntervalOnThePostedThread()
    {
        int pumps = 0;
        using UiPump pump = Pump(() => pumps++);
        pump.Start();
        for (int tick = 0; tick < 10; tick++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            pumps.Should().Be(tick, "nothing runs until the UI thread runs what was posted");
            RunPosted();
        }
        pumps.Should().Be(10);
        _stalls.Should().BeEmpty();
    }

    [Fact]
    public void APumpThatThrowsDoesntStopTheNextOne()
    {
        int pumps = 0;
        using UiPump pump = Pump(() =>
        {
            pumps++;
            if (pumps == 1)
                throw new InvalidOperationException("one bad read");
        });
        pump.Start();
        _time.Advance(TimeSpan.FromMilliseconds(100));
        FluentActions.Invoking(RunPosted).Should().Throw<InvalidOperationException>();
        _time.Advance(TimeSpan.FromMilliseconds(100));
        RunPosted();
        pumps.Should().Be(2);
    }

    [Fact]
    public void OnlyOnePumpWaitsAtATimeAndALateOneIsReportedAsAStall()
    {
        int pumps = 0;
        using UiPump pump = Pump(() => pumps++);
        pump.Start();
        _time.Advance(TimeSpan.FromMilliseconds(100));
        RunPosted();

        // The UI thread is held up for 8 s: the timer keeps firing, but one pump waits, not eighty.
        for (int tick = 0; tick < 80; tick++)
            _time.Advance(TimeSpan.FromMilliseconds(100));
        _posted.Should().HaveCount(1);
        RunPosted();

        pumps.Should().Be(2);
        _stalls.Should().ContainSingle().Which.Should().BeCloseTo(TimeSpan.FromSeconds(8), TimeSpan.FromMilliseconds(150));
    }
}
