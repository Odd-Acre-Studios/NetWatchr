using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

public sealed class RunFoldersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary><b>What breaks if this fails:</b> two runs started at once play each other's game and lose each other's pictures.</summary>
    [Fact]
    public async Task RunsThatStartInTheSameMomentGetAFolderEach()
    {
        GameProject game = new(_root, "P", "C", "1", "6000.0.0f1", Networked: false) { PlaytestsFolder = _root };
        DateTimeOffset at = new(2027, 1, 2, 5, 0, 0, TimeSpan.Zero);
        using Barrier start = new(8);
        string[] folders = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            return RunFolders.New(game, at);
        }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        folders.Should().OnlyHaveUniqueItems();
        Directory.GetDirectories(_root).Should().BeEquivalentTo(folders);
    }
}
