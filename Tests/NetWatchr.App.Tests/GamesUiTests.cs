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
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"), "test-game");

    public GamesUiTests() => MakeGame(_folder, "Test Game");

    private static void MakeGame(string folder, string product, bool manifest = false)
    {
        if (manifest)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "netwatchr.json"), "{}");
        }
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
        string second = Path.Combine(root, "second-game");
        string third = Path.Combine(root, "third-game");
        MakeGame(second, "Second Game");
        MakeGame(third, "Third Game");
        using UiHarness ui = UiHarness.Start(saved: new MemorySettings { Stored = new Core.Settings.AppSettings { GameFolders = [_folder, second, third] } });
        ShowGames(ui);
        GamesViewModel games = ui.ViewModel.Games;
        ListBox list = ui.Named<ListBox>("GameList");
        Control Item(int index) => list.ContainerFromIndex(index) ?? throw new InvalidOperationException("No item " + index);

        ui.Click(Item(2));
        games.Games.Select(g => g.Title).Should().Equal(["Test Game", "Second Game", "Third Game"], "a click selects, it doesn't move");

        ui.Drag(Item(2), Item(0));

        games.Games.Select(g => g.Title).Should().Equal("Third Game", "Test Game", "Second Game");
        games.SelectedGame!.Title.Should().Be("Third Game", "the dragged game stays selected");
        ui.Settings.Stored.GameFolders.Should().Equal([third, _folder, second], "the order is saved for the next run");
        ui.LogText.Should().Contain("moved game Third Game to place 1");
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> a new game cloned beside the others has to be added by hand (Matt, 2026-12-21:
    /// "autodiscovers games"), or a game Matt removed keeps coming back (0.18.0).
    /// </summary>
    [Fact]
    public Task AGameBesideTheOthersIsFoundAndStaysGoneOnceRemoved() => TestApp.Run(() =>
    {
        string found = Path.Combine(Path.GetDirectoryName(_folder)!, "example-game");
        MakeGame(found, "Example Game", manifest: true);
        using UiHarness ui = Start(_folder);
        GamesViewModel games = ui.ViewModel.Games;
        games.Games.Select(g => g.Title).Should().Equal(["Test Game", "Example Game"], "the game beside the listed one is found at start");
        ui.LogText.Should().MatchRegex(@"found game Example Game in \S*example-game", "logged (the user folder redacted)");

        ui.Click(ui.Named<ListBox>("GameList").ContainerFromIndex(1)!);
        ui.Click(ui.Named<Button>("RemoveGameButton"));
        ui.Click(ui.Named<Button>("ReloadGamesButton"));
        games.Games.Select(g => g.Title).Should().Equal(["Test Game"], "a removed game isn't found again");
        ui.Settings.Stored.RemovedGames.Should().Equal(found);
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
        (row.Title, row.Detail).Should().Be(("Test Game", "v0.3.0  |  Unity 6000.7.0f1  |  networked"));
        games.SelectedGame.Should().Be(row);
        ui.Settings.Stored.GameFolders.Should().Equal(_folder);
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> a game deleted and cloned again elsewhere shows twice, one of them broken, or
    /// loses its place (Matt, 2026-12-20: "I should be able to blow away the repo, reclone it somewhere else on the
    /// machine, and NetWatchr shouldn't even notice").
    /// </summary>
    [Fact]
    public Task AGameClonedAgainElsewhereTakesItsOldPlaceWhenItsNewFolderIsAdded() => TestApp.Run(() =>
    {
        string root = Path.GetDirectoryName(_folder)!;
        string other = Path.Combine(root, "other-game");
        string gone = Path.Combine(root, "test-game-old-clone");
        string moved = Path.Combine(root, "elsewhere", "test-game");
        MakeGame(other, "Other Game");
        MakeGame(moved, "Test Game");
        var saved = new MemorySettings
        {
            Stored = new Core.Settings.AppSettings
            {
                GameFolders = [gone, other],
                GameNames = new Dictionary<string, string> { [gone] = "Test Game", [other] = "Other Game" },
            },
        };
        using UiHarness ui = UiHarness.Start(saved: saved);
        ShowGames(ui);
        GamesViewModel games = ui.ViewModel.Games;
        games.Games.Select(g => g.Title).Should().Equal(["Test Game", "Other Game"], "a game whose folder is gone keeps its name");

        games.PickFolder = () => Task.FromResult<string?>(moved);
        ui.Click(ui.Named<Button>("AddGameButton"));
        ui.Settle();

        games.Games.Select(g => g.Folder).Should().Equal([moved, other], "the new clone takes the old one's place, not a second row");
        games.Games[0].Game.Should().NotBeNull();
        ui.Settings.Stored.GameFolders.Should().Equal(moved, other);
        ui.Settings.Stored.GameNames.Should().ContainKey(moved).WhoseValue.Should().Be("Test Game");
    });

    [Fact]
    public Task AFolderThatIsntAGameSaysWhyAndCantBeLaunched() => TestApp.Run(() =>
    {
        string empty = Path.Combine(Path.GetDirectoryName(_folder)!, "empty");
        Directory.CreateDirectory(empty);
        using UiHarness ui = Start(empty);
        GameRowViewModel row = ui.ViewModel.Games.Games.Single();
        row.Detail.Should().StartWith("Not usable: not a Unity project");
        ui.Named<Button>("StartButton").IsEffectivelyEnabled.Should().BeFalse("a command that can't run disables its button");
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
        ui.LogText.Should().Contain("User: launch Test Game: 2 client(s), headless False, bots True").And.Contain("User: stop all");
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
        ui.Builds.Files.Add(Path.Combine(_folder, "Build", "Win64", "Test Game_Data", "Managed", "OddAcre.Template.Tooling.Telemetry.dll"));
        ui.Builds.Files.Add(Path.Combine(_folder, "Build", "LinuxServer", "Test Game_Data", "Managed", "OddAcre.Template.Tooling.Telemetry.dll"));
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

    /// <summary>
    /// <b>What breaks if this fails:</b> single player and multiplayer are two ways to start again (Matt, 2026-12-16: "Just
    /// choose if you want SP or MP and then choose your options based on your choice"), or the choice isn't kept.
    /// </summary>
    [Fact]
    public Task ChoosingMultiplayerShowsItsOptionsAndStartLaunchesAServerAndClients() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        GamesViewModel games = ui.ViewModel.Games;
        ui.Named<NumericUpDown>("ClientCount").IsEffectivelyVisible.Should().BeFalse("single player is the first choice; it has no clients");

        ui.Click(ui.Named<RadioButton>("MultiplayerChoice"));
        ui.Named<NumericUpDown>("ClientCount").IsEffectivelyVisible.Should().BeTrue();
        ui.Named<Button>("RelaunchButton").IsEffectivelyVisible.Should().BeTrue();
        games.Clients = 2;
        ui.Click(ui.Named<Button>("StartButton"));
        ui.Run(TimeSpan.FromSeconds(4));

        ui.Games.Launched.Values.Select(l => l.Spec.Label).Should().Equal("server", "client1", "client2");
        ui.Settings.Stored.Multiplayer.Should().BeTrue("the choice is kept for the next run");
        games.StopAllCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(4));
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> a build older than the project starts with nothing said (Matt played one,
    /// 2026-12-16), or the warning can't be passed to play it anyway.
    /// </summary>
    [Fact]
    public Task AStaleBuildIsWarnedAboutOnceThenStartsIfStartedAgain() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        GamesViewModel games = ui.ViewModel.Games;
        games.StaleBuild = _ => "The build (2026-12-16 02:18 UTC) is older than the last commit (2026-12-16 04:40 UTC).";
        ui.Click(ui.Named<Button>("StartButton"));
        ui.Run(TimeSpan.FromSeconds(1));

        ui.Games.Launched.Should().BeEmpty("the first Start only warns");
        games.Output.Last().Should().EndWith("Choose Build first: Development to build it, or Start again to use it as it is.");

        ui.Click(ui.Named<Button>("StartButton"));
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Games.Launched.Should().ContainSingle("started again, it plays the build it warned about");
        ui.Games.Stop(ui.Games.Launched.Keys.Single(), unregister: true);
        ui.Run(TimeSpan.FromSeconds(2));
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> Build first goes back to No each time NetWatchr starts, and the next Start plays
    /// an old build (Matt, 2026-12-16).
    /// </summary>
    [Fact]
    public Task BuildFirstIsKeptForEachGame() => TestApp.Run(() =>
    {
        string second = Path.Combine(Path.GetDirectoryName(_folder)!, "second-game");
        MakeGame(second, "Second Game");
        var saved = new MemorySettings { Stored = new Core.Settings.AppSettings { GameFolders = [_folder, second] } };
        using (UiHarness ui = UiHarness.Start(saved: saved))
        {
            ShowGames(ui);
            ui.ViewModel.Games.BuildFirst = BuildFirst.Development;
            ui.ViewModel.Games.SelectedGame = ui.ViewModel.Games.Games[1];
            ui.Settle();
            ui.ViewModel.Games.BuildFirst.Should().Be(BuildFirst.No, "the other game has its own choice");
        }
        using UiHarness again = UiHarness.Start(saved: saved);
        ShowGames(again);
        again.ViewModel.Games.SelectedGame!.Folder.Should().Be(_folder);
        again.ViewModel.Games.BuildFirst.Should().Be(BuildFirst.Development, "kept between runs");
        again.Named<ComboBox>("BuildFirstChoice").SelectedItem.Should().Be(BuildFirst.Development);
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> the only way out of a single-player game is its own window (Matt, 2026-12-24: "I
    /// don't want to have to alt-f4 to close the server every time").
    /// </summary>
    [Fact]
    public Task StopAllQuitsASinglePlayerGame() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        ui.ViewModel.Games.StaleBuild = _ => null;
        ui.Click(ui.Named<Button>("StartButton"));
        ui.Run(TimeSpan.FromSeconds(3));
        ui.Games.Launched.Should().ContainSingle();

        ShowGames(ui);
        ui.Click(ui.Named<Button>("StopAllButton"));
        ui.Run(TimeSpan.FromSeconds(4));
        FakeGames.FakeProcess player = ui.Games.Launched.Values.Single().Process;
        (player.HasExited, player.Killed).Should().Be((true, false), "asked, it quit by itself");
        ui.ViewModel.Games.Output.Should().Contain(line => line.EndsWith("Stopped: player quit.", StringComparison.Ordinal));
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> single player of a game that needs a server starts the game with nothing to join
    /// (Matt, 2026-12-27: "If I click single player, I expect to connect to that as my server").
    /// </summary>
    [Fact]
    public Task SinglePlayerOnAServerStartsBothAndStopsTheServerWithTheGame() => TestApp.Run(() =>
    {
        File.WriteAllText(Path.Combine(_folder, "netwatchr.json"), """{"singlePlayer":"server"}""");
        using UiHarness ui = Start(_folder);
        ui.ViewModel.Games.StaleBuild = _ => null;
        ui.Click(ui.Named<RadioButton>("SinglePlayerChoice"));
        ui.Click(ui.Named<Button>("StartButton"));
        ui.Run(TimeSpan.FromSeconds(4));
        ui.Games.Launched.Values.Select(each => each.Spec.Label).Should().Equal("server", "client1");
        ShowGames(ui);
        ui.Named<Button>("StartButton").IsEffectivelyEnabled.Should().BeFalse("one game at a time");

        ui.Games.Stop(ui.Games.Launched.Keys.Max(), unregister: true);
        ui.Run(TimeSpan.FromSeconds(4));
        FakeGames.FakeProcess server = ui.Games.Launched.Values.First().Process;
        (server.HasExited, server.Killed).Should().Be((true, false), "asked, it saved and quit");
        ui.Named<Button>("StartButton").IsEffectivelyEnabled.Should().BeTrue();
        ui.ViewModel.Games.Output.Last().Should().EndWith("The game closed, and its server with it.");
    });

    [Fact]
    public Task AnUnrealGameSaysItsEngineAndBuildsFirstUnlessToldNotTo() => TestApp.Run(() =>
    {
        string folder = Path.Combine(Path.GetDirectoryName(_folder)!, "raid");
        Directory.CreateDirectory(Path.Combine(folder, "Source"));
        File.WriteAllText(Path.Combine(folder, "Raid.uproject"), """{"EngineAssociation":"0.0-none"}""");
        File.WriteAllText(Path.Combine(folder, "Source", "RaidServer.Target.cs"), "");
        var saved = new MemorySettings { Stored = new Core.Settings.AppSettings { GameFolders = [folder] } };
        using (UiHarness ui = UiHarness.Start(saved: saved))
        {
            ShowGames(ui);
            ui.ViewModel.Games.SelectedGame!.Detail.Should().Be("v?  |  Unreal 0.0-none  |  networked");
            ui.Named<ComboBox>("BuildFirstChoice").SelectedItem.Should().Be(BuildFirst.Development);
            ui.ViewModel.Games.BuildFirst = BuildFirst.No;
        }
        using UiHarness again = UiHarness.Start(saved: saved);
        again.ViewModel.Games.BuildFirst.Should().Be(BuildFirst.No, "his choice is kept");
    });

    [Fact]
    public Task PlayStartsTheGameShowsItsLinesAndSavesTheSessionWhenItCloses() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        GamesViewModel games = ui.ViewModel.Games;
        games.Seed = 482913;
        ui.Click(ui.Named<RadioButton>("SinglePlayerChoice"));
        ui.Click(ui.Named<Button>("StartButton"));
        ui.Run(TimeSpan.FromSeconds(1));

        (ProcessSpec spec, _) = ui.Games.Launched.Values.Single();
        spec.Arguments.Should().ContainInConsecutiveOrder("-seed", "482913");
        games.Output.Should().Contain(line => line.EndsWith("1.2 session.started seed=7", StringComparison.Ordinal));
        // Up and running: the Sessions page shows it, and the page is free (Matt, 2026-12-16: it stayed with Cancel lit).
        ui.Named<TabControl>("Tabs").SelectedIndex.Should().Be(0, "a game that's up shows on the Sessions page");
        games.Busy.Should().BeFalse("starting is done; nothing to cancel");
        ShowGames(ui);
        ui.Named<Button>("CancelButton").IsEffectivelyEnabled.Should().BeFalse();
        games.Watching.Should().BeTrue("its lines are still followed until it closes");
        ui.Named<Button>("StartButton").IsEffectivelyEnabled.Should().BeFalse("one game at a time");

        ui.Games.Stop(ui.Games.Launched.Keys.Single(), unregister: true);
        ui.Run(TimeSpan.FromSeconds(2));
        games.Output.Last().Should().MatchRegex(@"The game closed\. Session saved: \d{4}-\d\d-\d\d_\d\d-\d\d-\d\d\.log$");
        games.Watching.Should().BeFalse();
        ui.Plays.Saved.Should().StartWith("1.2 session.started seed=7").And.Contain(line => line.StartsWith("# The game closed (exit 0)", StringComparison.Ordinal));
        ui.LogText.Should().Contain("User: play Test Game (seed 482913)");
    });
}
