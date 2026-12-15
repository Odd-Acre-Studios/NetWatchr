using Avalonia.Controls;
using NetWatchr.App.ViewModels;
using NetWatchr.Core.Games;
using NetWatchr.Core.Presentation;

namespace NetWatchr.App.Tests;

/// <summary>
/// The Games page through the real window: a folder added, built and launched, the launched processes watched and
/// stopped. The game is a minimal Unity project on disk; its processes are simulated (FakeGames) and its builds too.
/// </summary>
public sealed class GamesUiTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"), "proto-test");

    public GamesUiTests() => MakeGame(_folder, "Proto - Test");

    private static void MakeGame(string folder, string product)
    {
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        Directory.CreateDirectory(Path.Combine(folder, "Packages"));
        Directory.CreateDirectory(Path.Combine(folder, "Build", "Win64"));
        File.WriteAllText(Path.Combine(folder, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.7.0f1\n");
        File.WriteAllText(Path.Combine(folder, "ProjectSettings", "ProjectSettings.asset"),
            "PlayerSettings:\n  companyName: Odd Acre Studios\n  productName: " + product + "\n  bundleVersion: 0.3.0\n");
        File.WriteAllText(Path.Combine(folder, "Packages", "manifest.json"), """{"dependencies":{"com.unity.netcode":"7.2.0"}}""");
        File.WriteAllText(Path.Combine(folder, "Build", "Win64", product + ".exe"), "");
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> the games list can't be put in Matt's order (2026-12-15: "make the games list on
    /// the left sortable"), or the order is lost when NetWatchr restarts, or a plain click moves a game.
    /// </summary>
    [Fact]
    public Task DraggingAGameMovesItAndTheOrderIsKept() => TestApp.Run(() =>
    {
        string root = Path.GetDirectoryName(_folder)!;
        string second = Path.Combine(root, "proto-second");
        string third = Path.Combine(root, "proto-third");
        MakeGame(second, "Proto - Second");
        MakeGame(third, "Proto - Third");
        using UiHarness ui = UiHarness.Start(saved: new MemorySettings { Stored = new Core.Settings.AppSettings { GameFolders = [_folder, second, third] } });
        ShowGames(ui);
        GamesViewModel games = ui.ViewModel.Games;
        ListBox list = ui.Named<ListBox>("GameList");
        Control Item(int index) => list.ContainerFromIndex(index) ?? throw new InvalidOperationException("No item " + index);

        ui.Click(Item(2));
        games.Games.Select(g => g.Title).Should().Equal(["Proto - Test", "Proto - Second", "Proto - Third"], "a click selects, it doesn't move");

        ui.Drag(Item(2), Item(0));

        games.Games.Select(g => g.Title).Should().Equal("Proto - Third", "Proto - Test", "Proto - Second");
        games.SelectedGame!.Title.Should().Be("Proto - Third", "the dragged game stays selected");
        ui.Settings.Stored.GameFolders.Should().Equal([third, _folder, second], "the order is saved for the next run");
        ui.LogText.Should().Contain("moved game Proto - Third to place 1");
    });

    private static UiHarness Start(string folder)
    {
        UiHarness ui = UiHarness.Start(saved: new MemorySettings { Stored = new Core.Settings.AppSettings { GameFolders = [folder] } });
        ShowGames(ui);
        return ui;
    }

    /// <summary>Opens the Games tab, as Matt would: a tab that isn't shown isn't drawn.</summary>
    private static void ShowGames(UiHarness ui)
    {
        ui.Named<TabControl>("Tabs").SelectedIndex = 1;
        ui.Settle();
    }

    [Fact]
    public Task AddingAFolderListsTheGameAndRemembersIt() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ShowGames(ui);
        GamesViewModel games = ui.ViewModel.Games;
        games.PickFolder = () => Task.FromResult<string?>(_folder);
        ui.Named<Button>("AddGameButton").Command!.Execute(null);
        ui.Settle();

        GameRowViewModel row = games.Games.Single();
        (row.Title, row.Detail).Should().Be(("Proto - Test", "v0.3.0  |  Unity 6000.7.0f1  |  networked"));
        games.SelectedGame.Should().Be(row);
        ui.Settings.Stored.GameFolders.Should().Equal(_folder);
    });

    [Fact]
    public Task AFolderThatIsntAGameSaysWhyAndCantBeLaunched() => TestApp.Run(() =>
    {
        string empty = Path.Combine(Path.GetDirectoryName(_folder)!, "empty");
        Directory.CreateDirectory(empty);
        using UiHarness ui = Start(empty);
        GameRowViewModel row = ui.ViewModel.Games.Games.Single();
        row.Detail.Should().StartWith("Not usable: not a Unity project");
        ui.Named<Button>("LaunchButton").IsEffectivelyEnabled.Should().BeFalse("a command that can't run disables its button");
    });

    [Fact]
    public Task LaunchingStartsAServerAndClientsThatShowInSessionsAndStopAllQuitsThem() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        GamesViewModel games = ui.ViewModel.Games;
        games.Clients = 2;
        games.Bots = true;
        games.LaunchCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(4));

        ui.Games.Launched.Values.Select(l => l.Spec.Label).Should().Equal("server", "client1", "client2");
        ui.Named<TabControl>("Tabs").SelectedIndex.Should().Be(0, "a launch shows the Sessions page, where its processes are watched");
        ui.Games.Launched.Values.Last().Spec.Arguments.Should().Contain("-bot");
        ui.ViewModel.Sessions.Processes.Select(p => (p.Name, p.Status)).Should().Equal(("server", "live"), ("client1", "live"), ("client2", "live"));
        games.Output.Last().Should().Contain("Running. Logs: ");
        ui.Settings.Stored.Launch.Should().Be(new LaunchPlan { Clients = 2, Bots = true }, "the plan is remembered");

        games.StopAllCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(4));
        ui.LogText.Should().Contain("User: launch Proto - Test: 2 client(s), headless False, bots True").And.Contain("User: stop all");
        games.Output.Last().Should().EndWith("Stopped: client1 quit, client2 quit, server quit.");
        ui.ViewModel.Sessions.Processes.Should().OnlyContain(p => p.Status == "ended");
    });

    [Fact]
    public Task TheSelectedProcessCanBeRestartedOrStoppedAndOneThatWontQuitIsKilled() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        ui.ViewModel.Games.Clients = 1;
        ui.ViewModel.Games.LaunchCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(4));
        SessionsViewModel sessions = ui.ViewModel.Sessions;
        sessions.SelectedProcess = sessions.Processes.Single(p => p.Name == "client1");
        ui.Settle();
        sessions.SelectedIsLaunched.Should().BeTrue();
        ui.Named<TextBlock>("DetailLine").Text.Should().EndWith("launched by NetWatchr");

        sessions.RestartSelectedCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(4));
        sessions.ActionStatus.Should().StartWith("client1 restarted (process ");
        sessions.SelectedProcess!.ProcessId.Should().Be(ui.Games.Launched.Keys.Max(), "the restarted process is selected once it's live");
        ui.LogText.Should().Contain("User: restart client1 (process ");
        ui.Games.Launched.Values.Count(l => l.Spec.Label == "client1").Should().Be(2);

        ui.Games.QuitWhenAsked = false;
        sessions.SelectedProcess = sessions.Processes.Last(p => p.Name == "client1");
        ui.Settle();
        sessions.StopSelectedCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(12));
        sessions.ActionStatus.Should().Be("client1: didn't quit in time; killed.");
        ui.Games.Launched.Values.Last().Process.Killed.Should().BeTrue();
    });

    [Fact]
    public Task AFailedBuildSaysSoAndLaunchesNothing() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        ui.Builds.Installed = false;
        GamesViewModel games = ui.ViewModel.Games;
        games.BuildFirst = BuildFirst.Development;
        games.LaunchCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(1));

        games.Output.Should().Contain(line => line.EndsWith("Unity 6000.7.0f1 isn't installed (the Unity Hub's editors folder).", StringComparison.Ordinal));
        ui.Games.Launched.Should().BeEmpty();
        games.Busy.Should().BeFalse();
    });

    [Fact]
    public Task ADevelopmentBuildRunsAndReportsItsResult() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        ui.Builds.Files.Add(Path.Combine(_folder, "Build", "Win64", "Proto - Test_Data", "Managed", "OddAcre.Proto.Telemetry.dll"));
        ui.Builds.Files.Add(Path.Combine(_folder, "Build", "LinuxServer", "Proto - Test_Data", "Managed", "OddAcre.Proto.Telemetry.dll"));
        ui.Click(ui.Named<Button>("BuildDevelopmentButton"));
        ui.Run(TimeSpan.FromSeconds(1));

        ui.Builds.Builds.Should().Be(2, "a networked game's development build is its Windows player and its Linux server (2026-12-14)");
        ui.ViewModel.Games.Output.Should().Contain(line => line.EndsWith("Build succeeded: Build/Win64 (fake)", StringComparison.Ordinal));
    });

    public void Dispose()
    {
        string root = Path.GetDirectoryName(_folder)!;
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public Task RelaunchStopsWhatRunsAndLaunchesWithTheNewSettings() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        GamesViewModel games = ui.ViewModel.Games;
        games.Clients = 1;
        games.LaunchCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(4));
        games.Clients = 2;
        games.Bots = true;
        ShowGames(ui);
        ui.Named<Button>("RelaunchButton").Command!.Execute(null);
        ui.Run(TimeSpan.FromSeconds(8));

        ui.Games.Launched.Values.Select(l => l.Spec.Label).Should().Equal("server", "client1", "server", "client1", "client2");
        ui.Games.Launched.Values.Take(2).Should().OnlyContain(l => l.Process.HasExited && !l.Process.Killed, "the first session quit cleanly");
        ui.Games.Launched.Values.Last().Spec.Arguments.Should().Contain("-bot");
    });

    [Fact]
    public Task PlayStartsTheGameShowsItsLinesAndSavesTheSessionWhenItCloses() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        GamesViewModel games = ui.ViewModel.Games;
        games.Seed = 482913;
        ui.Click(ui.Named<Button>("PlayButton"));
        ui.Run(TimeSpan.FromSeconds(1));

        (ProcessSpec spec, _) = ui.Games.Launched.Values.Single();
        spec.Arguments.Should().ContainInConsecutiveOrder("-seed", "482913");
        games.Output.Should().Contain(line => line.EndsWith("1.2 session.started seed=7", StringComparison.Ordinal));
        games.Busy.Should().BeTrue("the session is watched until the game closes");

        ui.Games.Stop(ui.Games.Launched.Keys.Single(), unregister: true);
        ui.Run(TimeSpan.FromSeconds(2));
        games.Output.Last().Should().MatchRegex(@"The game closed\. Session saved: \d{4}-\d\d-\d\d_\d\d-\d\d-\d\d\.log$");
        ui.Plays.Saved.Should().StartWith("1.2 session.started seed=7").And.Contain(line => line.StartsWith("# The game closed (exit 0)", StringComparison.Ordinal));
        ui.LogText.Should().Contain("User: play Proto - Test (seed 482913)");
    });
}
