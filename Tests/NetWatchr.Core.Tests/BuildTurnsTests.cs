using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a build waits for another game's for most of an hour and looks as if it hung.</summary>
public sealed class BuildTurnsTests
{
    private sealed class Said : IProgress<string>
    {
        public List<string> Lines { get; } = [];
        public void Report(string value) => Lines.Add(value);
    }

    [Fact]
    public async Task ABuildThatHasItsTurnSaysNothing()
    {
        Said said = new();
        using IDisposable turn = await BuildTurns.WaitAsync(new MemoryWorkspace(), new FakeTimeProvider(), "Build.bat", "Moth", said, TestContext.Current.CancellationToken);
        said.Lines.Should().BeEmpty();
    }

    [Fact]
    public async Task ABuildThatWaitsSaysForWhatAtOnceAndNowAndThen()
    {
        FakeTimeProvider time = new();
        MemoryWorkspace workspace = new() { Builds = "Beetle's build" };
        Said said = new();
        Task<IDisposable> waiting = BuildTurns.WaitAsync(workspace, time, "Build.bat", "Moth", said, TestContext.Current.CancellationToken);
        said.Lines.Should().ContainSingle().Which.Should().Be("Waiting for Beetle's build. This engine builds one thing at a time.");
        await PassAsync(time, TimeSpan.FromMinutes(5));
        said.Lines.Should().HaveCount(2);
        said.Lines[1].Should().Contain("Beetle's build, 5 min so far");
        workspace.Builds = "Wasp's build";
        await PassAsync(time, TimeSpan.FromSeconds(2));
        said.Lines[2].Should().Contain("Wasp's build");
        waiting.IsCompleted.Should().BeFalse();
        workspace.Builds = null;
        await PassAsync(time, TimeSpan.FromSeconds(2));
        (await waiting).Should().NotBeNull();
        said.Lines[^1].Should().Be("The other build is done, after 5 min.");
    }

    [Fact]
    public async Task AWaitThatIsCanceledEnds()
    {
        using CancellationTokenSource stop = new();
        FakeTimeProvider time = new();
        Task<IDisposable> waiting = BuildTurns.WaitAsync(new MemoryWorkspace { Builds = "Beetle's build" }, time, "Build.bat", "Moth", null, stop.Token);
        await stop.CancelAsync();
        await FluentActions.Awaiting(() => waiting).Should().ThrowAsync<OperationCanceledException>();
    }

    private static async Task PassAsync(FakeTimeProvider time, TimeSpan span)
    {
        for (TimeSpan passed = TimeSpan.Zero; passed < span; passed += BuildTurns.Look)
        {
            time.Advance(BuildTurns.Look);
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }
}
