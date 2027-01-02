using NetWatchr.Core.Driving;

namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if these fail:</b> a game that stays up hears nothing, hears the wrong command, or is never let go.</summary>
public sealed class DriveDeskTests
{
    private readonly string _game = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static async Task<DriveOrder> NextAsync(DriveDesk desk)
    {
        for (int wait = 0; wait < 500; wait++)
        {
            if (desk.Next() is { } order)
                return order;
            await Task.Delay(10, Stop);
        }
        throw new TimeoutException("No order came.");
    }

    private sealed class Listed(List<string> said) : IProgress<string>
    {
        public void Report(string value) => said.Add(value);
    }

    [Fact]
    public async Task StepsGoOneWayAndWhatHappenedComesBackEachTime()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using DriveDesk desk = DriveDesk.Open(_game, "")!;
        for (int turn = 1; turn <= 3; turn++)
        {
            List<string> said = [];
            Task<DriveResult?> asking = DriveDesk.AskAsync(_game.ToUpperInvariant() + "\\", "", "key w; shot the \"bag\"", TimeSpan.FromSeconds(7), new Listed(said), Stop);
            DriveOrder order = await NextAsync(desk);
            order.Steps.Select(each => each.Text).Should().Equal("key w", "shot the \"bag\"");
            order.Most.Should().Be(TimeSpan.FromSeconds(7));
            order.Said.Report("1.0 s  key w");
            order.Done(new DriveResult("it broke", [new DrivePicture("a.png", "1  the bag")], "sheet-1.png", ["an error"]));
            (await asking).Should().BeEquivalentTo(new DriveResult("it broke", [new DrivePicture("a.png", "1  the bag")], "sheet-1.png", ["an error"]));
            said.Should().Equal("1.0 s  key w");
        }
    }

    [Fact]
    public async Task WhoeverAskedCanGoAndTheNextOneIsHeard()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using DriveDesk desk = DriveDesk.Open(_game, "")!;
        using CancellationTokenSource gone = new();
        Task<DriveResult?> left = DriveDesk.AskAsync(_game, "", "wait 60", TimeSpan.FromMinutes(2), null, gone.Token);
        DriveOrder first = await NextAsync(desk);
        await gone.CancelAsync();
        await ((Func<Task>)(() => left)).Should().ThrowAsync<OperationCanceledException>();
        for (int wait = 0; wait < 500 && !first.Left.IsCancellationRequested; wait++)
            await Task.Delay(10, Stop);
        first.Left.IsCancellationRequested.Should().BeTrue();
        first.Done(new DriveResult("stopped", [], null, []));

        Task<DriveResult?> quitting = DriveDesk.AskAsync(_game, "", null, TimeSpan.FromSeconds(5), null, Stop);
        DriveOrder quit = await NextAsync(desk);
        quit.IsQuit.Should().BeTrue();
        quit.Done(new DriveResult(null, [], null, []));
        (await quitting)!.Problem.Should().BeNull();
    }

    [Fact]
    public async Task AskingRightAfterTheStartWaitsForIt()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Task<DriveResult?> asking = DriveDesk.AskAsync(_game, "", "wait 1", TimeSpan.FromSeconds(1), null, Stop);
        await Task.Delay(300, Stop);
        using DriveDesk desk = DriveDesk.Open(_game, "")!;
        (await NextAsync(desk)).Done(new DriveResult(null, [], null, []));
        (await asking)!.Problem.Should().BeNull();
    }

    /// <summary>The last answer is given while the command that kept the game up is ending.</summary>
    [Fact]
    public async Task AnAnswerJustBeforeTheEndStillArrives()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Task<DriveResult?> asking;
        using (DriveDesk desk = DriveDesk.Open(_game, "")!)
        {
            asking = DriveDesk.AskAsync(_game, "", null, TimeSpan.FromSeconds(1), null, Stop);
            (await NextAsync(desk)).Done(new DriveResult("it wouldn't quit", [], null, []));
        }
        (await asking)!.Problem.Should().Be("it wouldn't quit");
    }

    [Fact]
    public async Task OneGameIsUpUnderOneNameAndNoneAfterItsCommandEnds()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using (DriveDesk desk = DriveDesk.Open(_game, "")!)
        {
            DriveDesk.Open(_game, "").Should().BeNull();
            using DriveDesk? other = DriveDesk.Open(_game, "other");
            other.Should().NotBeNull();
        }
        (await DriveDesk.AskAsync(_game, "", "wait 1", TimeSpan.FromSeconds(1), null, Stop, TimeSpan.Zero)).Should().BeNull();
        using DriveDesk? again = DriveDesk.Open(_game, "");
        again.Should().NotBeNull();
    }
}
