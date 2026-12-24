using Avalonia.Controls;
using Avalonia.VisualTree;
using NetWatchr.App.ViewModels;
using NetWatchr.Core.Presentation;

namespace NetWatchr.App.Tests;

/// <summary>The sessions page, driven through the real window with game processes faked behind the monitor.</summary>
public sealed class SessionsUiTests
{
    private const string Sample = """{"type":"sample","t":12,"fps":143.6,"worstFrameMs":9,"gauges":{"players":2,"nodes":4},"connections":[{"id":1,"rttMs":56.3}]}""";

    [Fact]
    public Task WithNoGameRunningItSaysWhatWillShow() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Named<StackPanel>("EmptyState").IsVisible.Should().BeTrue();
        ui.Named<TextBlock>("EmptyTitle").Text.Should().Be("No game sessions yet");
    });

    [Fact]
    public Task AServerAndItsClientsShowAsOneSessionWithTheFirstSelected() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(1, "server", "server");
        ui.Games.Start(2, "client", "client1");
        ui.Games.Send(2, Sample);
        ui.Run(TimeSpan.FromSeconds(1));

        ui.Named<StackPanel>("EmptyState").IsVisible.Should().BeFalse();
        SessionsViewModel sessions = ui.ViewModel.Sessions;
        sessions.Processes.Select(p => p.Name).Should().Equal("server", "client1");
        SessionHeaderRow header = sessions.Rows[0].Should().BeOfType<SessionHeaderRow>().Subject;
        header.Heading.Should().MatchRegex(@"^Example Game  \d{4}-\d\d-\d\d \d\d:\d\d UTC$");
        (header.Summary, header.Expanded, header.Tone).Should().Be(("2 processes", true, Tone.Good));
        sessions.Rows.Skip(1).Should().Equal(sessions.Processes, "a live session is expanded");
        ProcessRowViewModel client = sessions.Processes[1];
        (client.Status, client.Tone, client.RoundTrip, client.FrameRate).Should().Be(("live", Tone.Good, "56 ms", "144 fps"));
        sessions.SelectedProcess!.Name.Should().Be("server");
        ui.Named<ListBox>("ProcessList").ItemCount.Should().Be(3, "the heading and two processes");
    });

    [Fact]
    public Task SelectingAProcessShowsItsGaugesEventsAndTheSessionsFlags() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(2, "client", "client1");
        ui.Games.Send(2, Sample);
        ui.Games.Send(2, """{"type":"event","t":13,"name":"node.gathered","fields":{"node":3}}""");
        ui.Games.Send(2, """{"type":"event","t":14,"name":"node.fell","fields":{"node":3}}""");
        ui.Games.Send(2, """{"type":"problem","t":15,"kind":"warning","text":"Cannot register prefab! Prefab NetNode is already registered."}""");
        ui.Run(TimeSpan.FromSeconds(1));

        SessionsViewModel sessions = ui.ViewModel.Sessions;
        sessions.SelectedProcess = sessions.Processes.Single();
        ui.Settle();
        ui.Named<TextBlock>("DetailTitle").Text.Should().Be("client1  (client, process 2)");
        sessions.Gauges.Should().Equal("nodes  4", "players  2");
        sessions.Events.Should().Equal("   13.0  node.gathered  node=3", "   14.0  node.fell  node=3");
        sessions.Flags.Single().Should().BeEquivalentTo(new { Tone = Tone.Warn });
        sessions.Flags.Single().Text.Should().EndWith("client1  warn  Cannot register prefab! Prefab NetNode is already registered.");
        sessions.Processes.Single().Tone.Should().Be(Tone.Warn, "a recent warning turns it amber");

        sessions.EventFilter = "fell";
        ui.Settle();
        sessions.Events.Should().Equal("   14.0  node.fell  node=3");
    });

    [Fact]
    public Task AProcessThatCrashesTurnsRedAndTheSessionEnds() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(2, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Games.Stop(2, unregister: false);
        ui.Run(TimeSpan.FromSeconds(3));

        ProcessRowViewModel row = ui.ViewModel.Sessions.Processes.Single();
        (row.Status, row.Tone).Should().Be(("lost", Tone.Bad));
        SessionHeaderRow header = (SessionHeaderRow)ui.ViewModel.Sessions.Rows.Single();
        header.Heading.Should().EndWith("(ended)");
        (header.Summary, header.Expanded, header.Tone).Should().Be(("1 process, ended", false, Tone.Bad));
        ui.LogText.Should().Contain("lost: stopped without unregistering");
    });

    [Fact]
    public Task EventsReadOldestFirstAndNewOnesAreAppendedAtTheBottom() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(2, "client", "client1");
        ui.Games.Send(2, """{"type":"event","t":1,"name":"node.gathered","fields":{}}""");
        ui.Run(TimeSpan.FromSeconds(1));
        SessionsViewModel sessions = ui.ViewModel.Sessions;
        var added = new List<string>();
        sessions.Events.CollectionChanged += (_, change) =>
        {
            if (change.NewItems is not null)
                added.AddRange(change.NewItems.Cast<string>());
            change.Action.Should().NotBe(System.Collections.Specialized.NotifyCollectionChangedAction.Reset, "a reader's place holds");
        };

        ui.Games.Send(2, """{"type":"event","t":2,"name":"node.fell","fields":{}}""");
        ui.Run(TimeSpan.FromSeconds(1));
        sessions.Events.Should().Equal("    1.0  node.gathered", "    2.0  node.fell");
        added.Should().Equal("    2.0  node.fell");
    });

    [Fact]
    public Task ThePlacementAndListWidthAreRestoredAndSavedOnClose() => TestApp.Run(() =>
    {
        var saved = new MemorySettings { Stored = new NetWatchr.Core.Settings.AppSettings { ProcessListWidth = 420 } };
        UiHarness ui = UiHarness.Start(saved: saved);
        ui.Games.Start(1, "server", "server");
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Named<Grid>("SessionsGrid").ColumnDefinitions[0].Width.Value.Should().Be(420);

        ui.Dispose();
        saved.Saves.Should().BeGreaterThan(0, "closing saves where the window was");
        saved.Stored.Window.Should().NotBeNull();
        saved.Stored.ProcessListWidth.Should().Be(420);
    });

    /// <summary>Matt, 2026-12-13: newest at the bottom, and the list kept scrolled there.</summary>
    [Fact]
    public Task TheEventListStaysOnTheNewestLineUnlessYouScrollUp() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(2, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));
        for (int i = 0; i < 200; i++)
            ui.Games.Send(2, "{\"type\":\"event\",\"t\":" + i + ",\"name\":\"node.gathered\",\"fields\":{}}");
        ui.Run(TimeSpan.FromSeconds(1));

        ScrollViewer viewer = (ScrollViewer)ui.Named<ListBox>("EventList").Scroll!;
        viewer.Extent.Height.Should().BeGreaterThan(viewer.Viewport.Height, "enough lines to scroll");
        viewer.Offset.Y.Should().BeApproximately(viewer.Extent.Height - viewer.Viewport.Height, 4, "it follows the newest line");

        // Scrolled up to read: new lines don't pull it back down.
        viewer.Offset = new Avalonia.Vector(0, 0);
        ui.Settle();
        for (int i = 200; i < 210; i++)
            ui.Games.Send(2, "{\"type\":\"event\",\"t\":" + i + ",\"name\":\"node.fell\",\"fields\":{}}");
        ui.Run(TimeSpan.FromSeconds(1));
        viewer.Offset.Y.Should().Be(0, "a reader's place holds");

        // Back at the bottom: it follows again.
        viewer.Offset = new Avalonia.Vector(0, viewer.Extent.Height);
        ui.Settle();
        ui.Games.Send(2, """{"type":"event","t":300,"name":"node.regrown","fields":{}}""");
        ui.Run(TimeSpan.FromSeconds(1));
        viewer.Offset.Y.Should().BeApproximately(viewer.Extent.Height - viewer.Viewport.Height, 4);
    });

    /// <summary>Matt, 2026-12-13: finished runs fold away, and a click opens or closes any session.</summary>
    [Fact]
    public Task AnEndedSessionCollapsesByItselfAndAClickTogglesIt() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(2, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));
        SessionsViewModel sessions = ui.ViewModel.Sessions;
        var header = (SessionHeaderRow)sessions.Rows[0];
        sessions.Rows.Should().HaveCount(2);

        header.ToggleCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(1));
        header.Expanded.Should().BeFalse("a click on a heading collapses its session");
        sessions.Rows.Should().Equal(header);
        sessions.SelectedProcess!.Name.Should().Be("client1", "the details stay on the process");

        header.ToggleCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(1));
        header.Expanded.Should().BeTrue();

        ui.Games.Stop(2, unregister: true);
        ui.Run(TimeSpan.FromSeconds(3));
        header.Expanded.Should().BeTrue("Matt opened it by hand: his choice stands");

        ui.Games.Start(3, "client", "client1", product: "Other Game");
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Games.Stop(3, unregister: true);
        ui.Run(TimeSpan.FromSeconds(3));
        var other = sessions.Rows.OfType<SessionHeaderRow>().Single(h => h.Heading.StartsWith("Other Game", StringComparison.Ordinal));
        (other.Expanded, other.Tone, other.Summary).Should().Be((false, Tone.Muted, "1 process, ended"), "an ended run folds away by itself");
        ui.LogText.Should().Contain("User: collapse Example Game");
    });

    /// <summary>
    /// <b>What breaks if this fails:</b> NetWatchr's controls don't match the game's F1 table, or a change made there
    /// doesn't reach the game.
    /// </summary>
    [Fact]
    public Task TheCommandsTabOffersTheProcessesTableAndRunsACommandWithItsArguments() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(2, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));
        SessionsViewModel sessions = ui.ViewModel.Sessions;
        sessions.SelectedProcess = sessions.Processes.Single();
        ui.Named<TabControl>("DetailTabs").SelectedIndex = 1;
        ui.Settle();

        sessions.Commands.Select(c => (c.Name, c.Place)).Should().Equal(
            ("net.emulate", "runs in this process"), ("diag.smoothness", "runs in this process"), ("stats.clear", "runs on the server"));
        CommandControl emulate = sessions.Commands[0];
        ArgumentControl latency = emulate.Arguments.Single();
        (latency.Label, latency.Min, latency.Max, latency.Value, latency.IsSlider).Should().Be(("Added round trip (ms)", 0m, 1000m, 0m, true));
        latency.Presets.Select(p => p.Label).Should().Equal("0", "50", "100", "150");
        ui.Named<ItemsControl>("CommandList").ItemCount.Should().Be(3);

        latency.Value = 150;
        emulate.RunCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Games.Received.Single().Line.Should().Be("{\"type\":\"command\",\"requestId\":\"nw-1\",\"name\":\"net.emulate\",\"args\":{\"latencyMs\":150}}");
        sessions.ActionStatus.Should().Be("net.emulate on client1: ran.");
        ui.LogText.Should().Contain("User: run net.emulate (latencyMs 150) on client1 (process 2)");
    });

    /// <summary>
    /// Matt, 2026-12-13: a slider that can't hit 100 exactly makes a test impossible to repeat; a choice should be
    /// buttons; and a change made in F1 should show in NetWatchr.
    /// </summary>
    [Fact]
    public Task SlidersSnapPresetsAreExactChoicesAreButtonsAndTheControlsFollowTheGame() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(2, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));
        SessionsViewModel sessions = ui.ViewModel.Sessions;
        sessions.SelectedProcess = sessions.Processes.Single();
        ui.Named<TabControl>("DetailTabs").SelectedIndex = 1;
        ui.Settle();
        ArgumentControl latency = sessions.Commands[0].Arguments.Single();
        CommandControl smoothness = sessions.Commands[1];

        latency.SliderValue = 99.2;
        latency.Value.Should().Be(100, "the slider snaps to its 5 ms steps");
        latency.Presets.Single(p => p.Value == 150).ChooseCommand.Execute(null);
        latency.Value.Should().Be(150, "a preset is that exact value");

        smoothness.ShowRun.Should().BeFalse("one choice: a click runs it");
        smoothness.Arguments.Single().Options.Select(o => o.Label).Should().Equal("Off", "On");
        smoothness.Arguments.Single().Options[0].ChooseCommand.Execute(null);
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Games.Received.Last().Line.Should().Contain("\"name\":\"diag.smoothness\"").And.Contain("\"on\":0");

        // F1 changed them in the game: the controls follow (the latency only once it has been sent, as Matt was editing it).
        ui.Games.Send(2, """{"type":"sample","t":20,"fps":144,"worstFrameMs":8,"gauges":{},"connections":[],"settings":{"net.emulate.latencyMs":300,"diag.smoothness.on":1}}""");
        ui.Run(TimeSpan.FromSeconds(1));
        smoothness.Arguments.Single().Options.Single(o => o.IsCurrent).Label.Should().Be("On");
        latency.Value.Should().Be(150, "Matt's unsent value isn't overwritten");
        sessions.Commands[0].RunCommand.Execute(null);
        ui.Games.Send(2, """{"type":"sample","t":21,"fps":144,"worstFrameMs":8,"gauges":{},"connections":[],"settings":{"net.emulate.latencyMs":250}}""");
        ui.Run(TimeSpan.FromSeconds(1));
        latency.Value.Should().Be(250, "once sent, it follows the game again");
    });

    /// <summary>
    /// Matt, 2026-12-13: a click on a session's heading froze NetWatchr and closed it (the list was rebuilt while the
    /// ListBox was still handling the click: "Index was out of range"). Real mouse clicks, through the real list.
    /// </summary>
    [Fact]
    public Task ClickingAHeadingWithTheMouseCollapsesAndExpandsItsSession() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(1, "server", "server");
        ui.Games.Start(2, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));
        SessionsViewModel sessions = ui.ViewModel.Sessions;
        sessions.SelectedProcess = sessions.Processes[1];
        ui.Settle();
        ListBox list = ui.Named<ListBox>("ProcessList");
        Control Heading() => list.GetVisualDescendants().OfType<Button>().First(button => button.Name == "SessionHeading");

        ui.Click(Heading());
        ui.Run(TimeSpan.FromMilliseconds(300));
        var header = (SessionHeaderRow)sessions.Rows.Single();
        header.Expanded.Should().BeFalse("a click collapses it");
        sessions.SelectedProcess!.Name.Should().Be("client1", "the details stay on the process");

        ui.Click(Heading());
        ui.Run(TimeSpan.FromMilliseconds(300));
        header.Expanded.Should().BeTrue("a second click expands it");
        sessions.Rows.Should().HaveCount(3);

        ui.Click(Heading());
        ui.Run(TimeSpan.FromMilliseconds(300));
        header.Expanded.Should().BeFalse();
    });

    /// <summary>
    /// Windows hands a process id out again (2026-12-14: an ended session's client2 and the next session's server were
    /// both process 62116; the page keyed rows by the id alone, stopped refreshing, and crashed when Matt clicked a
    /// heading). Each session keeps its own row, both refresh, and a real click on the old heading works.
    /// </summary>
    [Fact]
    public Task AProcessIdReusedInALaterSessionGetsItsOwnRowAndHeadingsStillClick() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(7, "client", "client2");
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Games.Stop(7, unregister: true);
        ui.Run(TimeSpan.FromSeconds(3));
        ui.Games.Start(7, "server", "server");
        ui.Games.Start(8, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));

        SessionsViewModel sessions = ui.ViewModel.Sessions;
        sessions.Rows.OfType<SessionHeaderRow>().Should().HaveCount(2, "the ended session and the new one");
        sessions.Processes.Select(p => (p.Name, p.ProcessId)).Should().Equal([("server", 7), ("client1", 8), ("client2", 7)],
            "the newest session first");
        sessions.Processes.Select(p => p.Status).Should().Equal("live", "live", "ended");

        ListBox list = ui.Named<ListBox>("ProcessList");
        Control OldHeading() => list.GetVisualDescendants().OfType<Button>().Where(button => button.Name == "SessionHeading")
            .First(button => button.DataContext is SessionHeaderRow { Expanded: false });
        ui.Click(OldHeading());
        ui.Run(TimeSpan.FromMilliseconds(300));
        sessions.Rows.Should().HaveCount(5, "the old session opened: two headings and three processes");

        sessions.SelectedProcess = sessions.Processes[2];
        ui.Settle();
        ui.Named<TextBlock>("DetailTitle").Text.Should().Be("client2  (client, process 7)", "the old session's process, not the live one");
        sessions.SelectedProcess = sessions.Processes[0];
        ui.Settle();
        ui.Named<TextBlock>("DetailTitle").Text.Should().Be("server  (server, process 7)");
    });

    /// <summary>
    /// The same id twice in one session (2026-12-24: hours of overlapping test runs were one session, and two of its
    /// clients were both process 100444; the page stopped refreshing, and a click on the heading closed NetWatchr).
    /// </summary>
    [Fact]
    public Task AProcessIdReusedWithinOneSessionGetsItsOwnRowAndTheHeadingStillClicks() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(1, "server", "server");
        ui.Games.Start(7, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Games.Stop(7, unregister: false);
        ui.Run(TimeSpan.FromSeconds(3));
        ui.Games.Start(7, "client", "client2");
        ui.Run(TimeSpan.FromSeconds(2));

        SessionsViewModel sessions = ui.ViewModel.Sessions;
        sessions.Rows.OfType<SessionHeaderRow>().Should().ContainSingle("the server ran throughout");
        sessions.Processes.Select(p => (p.Name, p.ProcessId, p.Status)).Should().Equal(
            ("server", 1, "live"), ("client1", 7, "lost"), ("client2", 7, "live"));

        ListBox list = ui.Named<ListBox>("ProcessList");
        Control Heading() => list.GetVisualDescendants().OfType<Button>().First(button => button.Name == "SessionHeading");
        ui.Click(Heading());
        ui.Run(TimeSpan.FromMilliseconds(300));
        sessions.Rows.Should().ContainSingle("a click collapses it");
        ui.Click(Heading());
        ui.Run(TimeSpan.FromMilliseconds(300));
        sessions.Rows.Should().HaveCount(4);

        sessions.SelectedProcess = sessions.Processes[1];
        ui.Settle();
        ui.Named<TextBlock>("DetailTitle").Text.Should().Be("client1  (client, process 7)");
        sessions.SelectedProcess = sessions.Processes[2];
        ui.Settle();
        ui.Named<TextBlock>("DetailTitle").Text.Should().Be("client2  (client, process 7)");
    });

    /// <summary>
    /// Matt, 2026-12-14: "something to the session so I can quickly cleanly quit the whole session". A real click on
    /// the heading's Stop all asks every running process of that session to quit, the clients before the server.
    /// </summary>
    [Fact]
    public Task ClickingStopAllQuitsTheWholeSessionClientsFirst() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Games.Start(1, "server", "server");
        ui.Games.Start(2, "client", "client1");
        ui.Run(TimeSpan.FromSeconds(1));
        ui.Settle();
        ListBox list = ui.Named<ListBox>("ProcessList");
        Button stop = list.GetVisualDescendants().OfType<Button>().First(button => button.Name == "StopSession");
        stop.IsVisible.Should().BeTrue("the session is running");

        ui.Click(stop);
        ui.Run(TimeSpan.FromSeconds(1));

        ui.Games.Received.Where(r => r.Line.Contains("\"name\":\"app.quit\"")).Select(r => r.ProcessId).Should().Equal([2, 1],
            "every process asked to quit, the client before the server");
        ((SessionHeaderRow)ui.ViewModel.Sessions.Rows.First()).Expanded.Should().BeTrue("Stop all doesn't toggle the heading");
    });

    /// <summary>
    /// Matt, 2026-12-20: "a button to NetWatchr that opens the session's folder". A real click on the heading's Folder
    /// opens the folder the session's game logs to (its logs, its screenshots), and a session with none has no button.
    /// </summary>
    [Fact]
    public Task ClickingFolderOpensTheSessionsFolder() => TestApp.Run(() =>
    {
        string folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"), "2026-12-20_21-49-19");
        Directory.CreateDirectory(folder);
        try
        {
            using UiHarness ui = UiHarness.Start();
            var opened = new List<string>();
            ui.ViewModel.Sessions.Open = opened.Add;
            ui.Games.Start(1, "local", null, logs: folder);
            ui.Run(TimeSpan.FromSeconds(1));
            ui.Settle();
            ListBox list = ui.Named<ListBox>("ProcessList");
            Button button = list.GetVisualDescendants().OfType<Button>().First(b => b.Name == "OpenSessionFolder");
            button.IsVisible.Should().BeTrue("the game said where it logs, and the folder is there");

            ui.Click(button);
            ui.Settle();

            opened.Should().Equal(folder);
            ((SessionHeaderRow)ui.ViewModel.Sessions.Rows.First()).Expanded.Should().BeTrue("Folder doesn't toggle the heading");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    });
}
