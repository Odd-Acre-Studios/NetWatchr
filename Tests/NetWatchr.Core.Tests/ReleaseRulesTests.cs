using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a pull request, a desk or a second run releases a game, or players get a development build.</summary>
public sealed class ReleaseRulesTests
{
    private static readonly GameProject Game = new("G", "Example", "", "0.1.0", "6000.7.0f1", true, "X.Tooling");
    private static readonly ReleasePlace Main = new(true, "refs/heads/main", "push", "studio/example");

    [Fact]
    public void OnlyMainInCiReleasesAndOnlyWithAPage()
    {
        ReleaseRules.NotHere(Main).Should().BeNull();
        ReleaseRules.NotHere(Main with { Event = "workflow_dispatch" }).Should().BeNull();
        ReleaseRules.NotHere(Main with { InCi = false }).Should().Contain("only CI releases");
        ReleaseRules.NotHere(Main with { ItchTarget = "" }).Should().Contain("no itch.io page");
        ReleaseRules.NotHere(Main with { Event = "pull_request" }).Should().Contain("only a push to main");
        ReleaseRules.NotHere(Main with { Ref = "refs/heads/other" }).Should().Contain("only a push to main");
        ReleaseRules.NotHere(Main with { ItchTarget = "studio" }).Should().Contain("isn't user/game");
    }

    [Theory]
    [InlineData("studio/example", true)]
    [InlineData("studio/example:windows", false)]
    [InlineData("--x/y", false)]
    [InlineData("a/b/c", false)]
    [InlineData("a b/c", false)]
    public void APageIsAUserAndAGame(string target, bool good) => ReleaseRules.IsTarget(target).Should().Be(good);

    [Fact]
    public void AVersionIsReleasedOnceAndNeverGoesBack()
    {
        ReleaseRules.NotNew("0.2.0", ["v0.1.0", "nightly"]).Should().BeNull();
        ReleaseRules.NotNew("0.1.0", []).Should().BeNull();
        ReleaseRules.NotNew("0.1.0", ["v0.1.0"]).Should().Contain("released already");
        ReleaseRules.NotNew("0.1.5", ["v0.1.0", "v0.10.0"]).Should().Contain("lower than the last release, 0.10.0");
    }

    [Fact]
    public void WhatPlayersGetIsOneGameWithoutTelemetry()
    {
        string[] good = ["Example.exe", "Example_Data/Managed/X.Game.dll"];
        ReleaseRules.Unfit(Game, good, split: false).Should().BeNull();
        ReleaseRules.Unfit(Game, [.. good, "Example_Data/Managed/X.Tooling.Telemetry.dll"], false).Should().Contain("development build");
        ReleaseRules.Unfit(Game, [.. good, "Old_Data/a"], false).Should().Contain("holds 2 games");
        ReleaseRules.Unfit(Game, ["Example_Data/a"], false).Should().Contain("no Example.exe");
    }

    [Fact]
    public void ASplitGameGoesWithBothItsServers()
    {
        string[] game = ["Example.exe", "Example_Data/a", "Server/Example.exe", "Server/Example_Data/a"];
        ReleaseRules.Unfit(Game, game, split: true).Should().Contain("no LinuxServer/Example.x86_64");
        ReleaseRules.Unfit(Game, [.. game, "LinuxServer/Example.x86_64", "LinuxServer/Example_Data/a"], split: true).Should().BeNull();
    }

    [Fact]
    public void AnUnrealGameHasItsProgramAtTheTop()
    {
        GameProject raid = Game with { Engine = GameEngine.Unreal, ProjectName = "Raid" };
        ReleaseRules.Unfit(raid, ["RaidClient.exe", "Raid/a.pak"], false).Should().BeNull();
        ReleaseRules.Unfit(raid, ["Raid/Binaries/Win64/RaidClient.exe"], false).Should().Contain("no program");
    }
}
