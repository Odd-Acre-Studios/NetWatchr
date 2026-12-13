using Avalonia.Controls;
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
        sessions.Processes[0].Heading.Should().MatchRegex(@"^Proto - Netcore  \d{4}-\d\d-\d\d \d\d:\d\d UTC$");
        sessions.Processes[1].Heading.Should().BeNull();
        ProcessRowViewModel client = sessions.Processes[1];
        (client.Status, client.Tone, client.RoundTrip, client.FrameRate).Should().Be(("live", Tone.Good, "56 ms", "144 fps"));
        sessions.SelectedProcess!.Name.Should().Be("server");
        ui.Named<ListBox>("ProcessList").ItemCount.Should().Be(2);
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
        sessions.Events.Should().Equal("   14.0  node.fell  node=3", "   13.0  node.gathered  node=3");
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
        row.Heading.Should().EndWith("(ended)");
        ui.LogText.Should().Contain("lost: stopped without unregistering");
    });
}
