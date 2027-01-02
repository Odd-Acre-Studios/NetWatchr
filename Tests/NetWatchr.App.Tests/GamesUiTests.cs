using Avalonia.Controls;
using NetWatchr.App.ViewModels;
using NetWatchr.Core.Games;
using NetWatchr.Core.Presentation;

namespace NetWatchr.App.Tests;

/// <summary>
/// The Games page through the real window: games found in their folder, built and launched, the launched processes watched and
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
    /// "autodiscovers games"), a game Matt hid comes back by itself, or there is no way to find it again (2027-01-01:
    /// "right click to hide/unhide").
    /// </summary>
    [Fact]
    public Task AFoundGameHidesAndUnhidesByRightClickAndKeepsItsPlace() => TestApp.Run(() =>
    {
        string root = Path.GetDirectoryName(_folder)!;
        string found = Path.Combine(root, "example-game");
        string last = Path.Combine(root, "last-game");
        MakeGame(found, "Example Game", manifest: true);
        MakeGame(last, "Last Game", manifest: true);
        MemorySettings saved = Saved(new Core.Settings.AppSettings { GameFolders = [_folder] });
        using (UiHarness ui = UiHarness.Start(saved: saved))
        {
            ShowGames(ui);
            Titles(ui).Should().Equal(["Test Game", "Example Game", "Last Game"], "games beside the listed one are found at start");
            ui.LogText.Should().MatchRegex(@"found game Example Game in \S*example-game", "logged (the user folder redacted)");

            RightClickChoose(ui, 1, "Hide");
            ui.Click(ui.Named<Button>("RefreshGamesButton"));
            Titles(ui).Should().Equal(["Test Game", "Last Game"], "Refresh doesn't bring a hidden game back");
            ui.ViewModel.Games.SelectedGame!.Title.Should().Be("Last Game", "the next game takes the selection");
            ui.Drag(ui.Named<ListBox>("GameList").ContainerFromIndex(1)!, ui.Named<ListBox>("GameList").ContainerFromIndex(0)!);
        }

        saved.Stored.HiddenGames.Should().Equal(found);
        saved.Stored.GameFolders.Should().Equal([last, _folder, found], "a drag moves past the hidden game too");
        using UiHarness again = UiHarness.Start(saved: saved);
        ShowGames(again);
        Titles(again).Should().Equal(["Last Game", "Test Game"], "hidden is remembered");

        again.Choose(again.Named<ComboBox>("GameFilterChoice"), GameFilter.Hidden);
        Titles(again).Should().Equal("Example Game");
        RightClickChoose(again, 0, "Unhide");
        Titles(again).Should().BeEmpty();
        again.ViewModel.Games.Heading.Should().Be("No games match the filter.");
        again.Choose(again.Named<ComboBox>("GameFilterChoice"), GameFilter.NotHidden);
        Titles(again).Should().Equal("Last Game", "Test Game", "Example Game");
        saved.Stored.HiddenGames.Should().BeEmpty();
    });

    [Fact]
    public Task TheListFiltersByState() => TestApp.Run(() =>
    {
        string root = Path.GetDirectoryName(_folder)!;
        string alone = Path.Combine(root, "alone");
        string broken = Path.Combine(root, "broken");
        string hidden = Path.Combine(root, "hidden");
        MakeGame(alone, "Alone Game");
        File.WriteAllText(Path.Combine(alone, "Packages", "manifest.json"), """{"dependencies":{}}""");
        Directory.CreateDirectory(broken);
        MakeGame(hidden, "Hidden Game");
        using UiHarness ui = UiHarness.Start(saved: Saved(new Core.Settings.AppSettings { GameFolders = [_folder, hidden, alone, broken], HiddenGames = [hidden] }));
        ShowGames(ui);
        ComboBox filter = ui.Named<ComboBox>("GameFilterChoice");
        foreach ((GameFilter choice, string[] titles) in new (GameFilter, string[])[]
        {
            (GameFilter.Networked, ["Test Game"]),
            (GameFilter.NotNetworked, ["Alone Game"]),
            (GameFilter.CantStart, ["broken"]),
            (GameFilter.Hidden, ["Hidden Game"]),
            (GameFilter.All, ["Test Game", "Hidden Game", "Alone Game", "broken"]),
            (GameFilter.NotHidden, ["Test Game", "Alone Game", "broken"]),
        })
        {
            ui.Choose(filter, choice);
            Titles(ui).Should().Equal(titles, choice.Name);
            ui.Named<ListBox>("GameList").ItemCount.Should().Be(titles.Length);
            ui.ViewModel.Games.SelectedGame.Should().NotBeNull("the page always shows a listed game");
        }
    });

    [Fact]
    public Task RightClickingEmptySpaceOpensNoMenu() => TestApp.Run(() =>
    {
        using UiHarness ui = Start(_folder);
        ui.RightClick(ui.Named<ListBox>("GameList")); // one row at the top: the middle is empty
        ui.Named<ListBox>("GameList").ContextMenu!.IsOpen.Should().BeFalse();
    });

    private static IEnumerable<string> Titles(UiHarness ui) => ui.ViewModel.Games.Games.Select(g => g.Title);

    private static void RightClickChoose(UiHarness ui, int index, string text)
    {
        ListBox list = ui.Named<ListBox>("GameList");
        ui.RightClick(list.ContainerFromIndex(index)!);
        list.ContextMenu!.IsOpen.Should().BeTrue();
        MenuItem item = list.ContextMenu.Items.OfType<MenuItem>().Single();
        item.Header.Should().Be(text);
        ui.ClickInPopup(item);
    }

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

    private static MemorySettings Saved(Core.Settings.AppSettings settings) => new() { Stored = settings };

    /// <summary>
    /// <b>What breaks if this fails:</b> there is no way to get a game into NetWatchr: "Add folder..." is gone, one games
    /// folder holds them all (Matt, 2027-01-01).
    /// </summary>
    [Fact]
    public Task ChoosingTheGamesFolderListsEveryGameInItAndAnotherFolderReplacesThem() => TestApp.Run(() =>
    {
        string root = Path.GetDirectoryName(_folder)!;
        string games = Path.Combine(root, "games");
        string others = Path.Combine(root, "others");
        MakeGame(Path.Combine(games, "b"), "Second Game", manifest: true);
        MakeGame(Path.Combine(games, "a"), "First Game", manifest: true);
        MakeGame(Path.Combine(games, "old"), "Old Project");
        MakeGame(Path.Combine(others, "c"), "Other Game", manifest: true);
        using UiHarness ui = UiHarness.Start();
        ui.Click(ui.Named<TabItem>("SettingsTab"));
        ui.Named<TextBlock>("GamesFolder").Text.Should().Be("Not chosen");
        ui.ViewModel.Settings.PickFolder = (_, _) => Task.FromResult<string?>(games);
        ui.Click(ui.Named<Button>("ChooseGamesFolderButton"));

        (ui.Named<TextBlock>("GamesFolder").Text, ui.Named<TextBlock>("GamesNote").Text).Should().Be((games, "2 games here."));
        ui.ViewModel.Games.Games.Select(g => g.Title).Should().Equal(["First Game", "Second Game"], "only projects with a netwatchr.json");
        ui.ViewModel.Games.SelectedGame!.Title.Should().Be("First Game");
        ui.Settings.Stored.GamesFolder.Should().Be(games);

        ui.ViewModel.Settings.PickFolder = (_, start) => Task.FromResult<string?>(start == games ? others : null);
        ui.Click(ui.Named<Button>("ChooseGamesFolderButton"));
        ui.ViewModel.Games.Games.Select(g => g.Title).Should().Equal("Other Game");

        ui.ViewModel.Settings.PickFolder = (_, _) => Task.FromResult<string?>(null);
        ui.Click(ui.Named<Button>("ChooseGamesFolderButton"));
        ui.Settings.Stored.GamesFolder.Should().Be(others, "closing the picker changes nothing");
    });

    [Fact]
    public Task TheAppsFolderIsKeptAndLookedInToo() => TestApp.Run(() =>
    {
        string apps = Path.Combine(Path.GetDirectoryName(_folder)!, "apps");
        Directory.CreateDirectory(Path.Combine(apps, "an-app"));
        using UiHarness ui = UiHarness.Start();
        ui.Click(ui.Named<TabItem>("SettingsTab"));
        ui.ViewModel.Settings.PickFolder = (_, _) => Task.FromResult<string?>(apps);
        ui.Click(ui.Named<Button>("ChooseAppsFolderButton"));
        ui.Settings.Stored.AppsFolder.Should().Be(apps);
        ui.Named<TextBlock>("AppsNote").Text.Should().Contain("can't list or build apps yet");

        MakeGame(Path.Combine(apps, "toy"), "Toy Game", manifest: true);
        ShowGames(ui);
        ui.Click(ui.Named<Button>("RefreshGamesButton"));
        ui.ViewModel.Games.Games.Select(g => g.Title).Should().Equal("Toy Game");
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> settings from before 2027-01-01 list nothing new, or keep folders that are long gone,
    /// or lose the template, which sits outside the games folder.
    /// </summary>
    [Fact]
    public Task OldSettingsFindTheirFoldersKeepWhatExistsAndDropWhatIsGone() => TestApp.Run(() =>
    {
        string root = Path.GetDirectoryName(_folder)!;
        string One(string name) => Path.Combine(root, "games", name);
        string template = Path.Combine(root, "templates", "template");
        string gone = Path.Combine(root, "gone");
        MakeGame(One("one"), "One Game", manifest: true);
        MakeGame(One("two"), "Two Game", manifest: true);
        MakeGame(One("new"), "New Game", manifest: true);
        MakeGame(template, "Template Game", manifest: true);
        Directory.CreateDirectory(Path.Combine(root, "apps"));
        MemorySettings saved = Saved(new Core.Settings.AppSettings
        {
            GameFolders = [One("two"), template, gone, One("one")],
            GameNames = new Dictionary<string, string> { [gone] = "Gone Game" },
            HiddenGames = [Path.Combine(root, "removed-and-gone")],
            BuildFirst = new Dictionary<string, string> { [gone] = "development", [One("one")] = "development" },
        });
        using UiHarness ui = UiHarness.Start(saved: saved);

        ui.ViewModel.Games.Games.Select(g => g.Title).Should().Equal("Two Game", "Template Game", "One Game", "New Game");
        Core.Settings.AppSettings now = ui.Settings.Stored;
        (now.GamesFolder, now.AppsFolder).Should().Be((Path.Combine(root, "games"), Path.Combine(root, "apps")));
        now.GameFolders.Should().Equal(One("two"), template, One("one"), One("new"));
        now.GameNames.Keys.Should().NotContain(gone);
        now.HiddenGames.Should().BeEmpty();
        now.BuildFirst.Keys.Should().Equal(One("one"));
        ui.LogText.Should().Contain("dropped game Gone Game");
    });

    /// <summary><b>What breaks if this fails:</b> starting NetWatchr without the games' drive connected empties the list for good.</summary>
    [Fact]
    public Task AGameOnADriveThatIsntConnectedStaysWithItsName() => TestApp.Run(() =>
    {
        if (!OperatingSystem.IsWindows() || Enumerable.Range('D', 23).Select(letter => (char)letter + ":\\").FirstOrDefault(drive => !Directory.Exists(drive)) is not { } missing)
            return; // only Windows has drives, and every letter may be taken
        string away = missing + "games\\away";
        using UiHarness ui = UiHarness.Start(saved: Saved(new Core.Settings.AppSettings
        {
            GamesFolder = missing + "games", GameFolders = [away], GameNames = new Dictionary<string, string> { [away] = "Away Game" },
        }));
        ui.ViewModel.Games.Games.Single().Title.Should().Be("Away Game");
        ui.Settings.Stored.GameNames[away].Should().Be("Away Game");
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> a game deleted and cloned again elsewhere shows twice, one of them broken, or
    /// loses its place (Matt, 2026-12-20: "I should be able to blow away the repo, reclone it somewhere else on the
    /// machine, and NetWatchr shouldn't even notice").
    /// </summary>
    [Fact]
    public Task AGameClonedAgainElsewhereTakesItsOldPlaceOnRefresh() => TestApp.Run(() =>
    {
        string root = Path.GetDirectoryName(_folder)!;
        string other = Path.Combine(root, "other-game");
        string moved = Path.Combine(root, "test-game-again");
        MakeGame(other, "Other Game");
        MemorySettings saved = Saved(new Core.Settings.AppSettings
        {
            GameFolders = [_folder, other], BuildFirst = new Dictionary<string, string> { [_folder] = "development" },
        });
        using UiHarness ui = UiHarness.Start(saved: saved);
        ShowGames(ui);
        Directory.Delete(_folder, recursive: true);
        MakeGame(moved, "Test Game", manifest: true);
        ui.Click(ui.Named<Button>("RefreshGamesButton"));

        GamesViewModel games = ui.ViewModel.Games;
        games.Games.Select(g => g.Folder).Should().Equal([moved, other], "the new clone takes the old one's place, not a second row");
        games.SelectedGame.Should().Be(games.Games[0]);
        ui.Named<ComboBox>("BuildFirstChoice").SelectedItem.Should().Be(BuildFirst.Development, "its choice comes with it");
        ui.Settings.Stored.GameFolders.Should().Equal(moved, other);
        ui.Settings.Stored.GameNames.Should().ContainKey(moved).WhoseValue.Should().Be("Test Game");
    });

    /// <summary><b>What breaks if this fails:</b> a Godot game isn't found, or offers a Start that can't work.</summary>
    [Fact]
    public Task AGodotGameIsListedButCantBeBuiltOrStartedYet() => TestApp.Run(() =>
    {
        string folder = Path.Combine(Path.GetDirectoryName(_folder)!, "godot-game");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "project.godot"), "[application]\nconfig/name=\"Godot Game\"\nconfig/features=PackedStringArray(\"4.7\", \"C#\")\n");
        File.WriteAllText(Path.Combine(folder, "netwatchr.json"), "{}");
        using UiHarness ui = UiHarness.Start(saved: Saved(new Core.Settings.AppSettings { GamesFolder = Path.GetDirectoryName(_folder) }));
        ShowGames(ui);
        ui.ViewModel.Games.SelectedGame!.Detail.Should().Be("v?  |  Godot 4.7  |  can't be started from here yet");
        foreach (string button in new[] { "StartButton", "BuildDevelopmentButton", "BuildReleaseButton" })
            ui.Named<Button>(button).IsEffectivelyEnabled.Should().BeFalse(button);
        ui.ViewModel.Games.SinglePlayerNote.Should().Be("NetWatchr can't build or start Godot games yet.");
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
        ui.Run(Launcher.QuitWait + TimeSpan.FromSeconds(2));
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
        ui.Builds.Files.Add(Path.Combine(_folder, "Build", "Win64", "Test Game.exe"));
        ui.Builds.Files.Add(Path.Combine(_folder, "Build", "LinuxServer", "Test Game.x86_64"));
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
