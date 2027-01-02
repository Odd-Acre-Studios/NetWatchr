using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a pull request, a desk or a second run releases a game, or players get a development build.</summary>
public sealed class ReleaseRulesTests
{
    private static readonly GameProject Game = new("G", "Example", "", "0.1.0", "6000.7.0f1", true, "X.Tooling");
    private static readonly ReleasePlace Main = new(true, "refs/heads/main", "push", "studio/example");

    private static byte[] Nothing(string file) => [];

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
        ReleaseRules.Unfit(Game, good, split: false, Nothing).Should().BeNull();
        ReleaseRules.Unfit(Game, [.. good, "Example_Data/Managed/X.Tooling.Telemetry.dll"], false, Nothing).Should().Contain("development build");
        ReleaseRules.Unfit(Game, [.. good, "Old_Data/a"], false, Nothing).Should().Contain("holds 2 games");
        ReleaseRules.Unfit(Game, ["Example_Data/a"], false, Nothing).Should().Contain("no Example.exe");
    }

    [Fact]
    public void ASplitGameGoesWithBothItsServers()
    {
        string[] game = ["Example.exe", "Example_Data/a", "Server/Example.exe", "Server/Example_Data/a"];
        ReleaseRules.Unfit(Game, game, split: true, Nothing).Should().Contain("no LinuxServer/Example.x86_64");
        ReleaseRules.Unfit(Game, [.. game, "LinuxServer/Example.x86_64", "LinuxServer/Example_Data/a"], split: true, Nothing).Should().BeNull();
    }

    [Fact]
    public void AnUnrealGameHasItsProgramAtTheTop()
    {
        GameProject raid = Game with { Engine = GameEngine.Unreal, ProjectName = "Raid" };
        ReleaseRules.Unfit(raid, ["RaidClient.exe", "Raid/a.pak"], false, Nothing).Should().BeNull();
        ReleaseRules.Unfit(raid, ["Raid/Binaries/Win64/RaidClient.exe"], false, Nothing).Should().Contain("no program");

        GameProject alone = raid with { Manifest = GameManifest.Parse("""{ "builtInServer": true }""").Manifest! };
        ReleaseRules.Unfit(alone, ["RaidClient.exe", "Raid/a.pak"], false, Nothing).Should().Contain("no Server folder");
        ReleaseRules.Unfit(alone, ["RaidClient.exe", "Server/RaidServer.exe"], false, Nothing).Should().BeNull();
    }

    /// <summary>It was looked for by one name, and a game's own has its own (2027-01-02).</summary>
    [Theory]
    [InlineData(GameEngine.Unity, "Example_Data/Managed/X.Own.dll", false)]
    [InlineData(GameEngine.Unity, "Example_Data/il2cpp_data/Metadata/global-metadata.dat", true)]
    [InlineData(GameEngine.Unreal, "Raid/Binaries/Win64/RaidClient-Win64-Shipping.exe", false)]
    public void TelemetryOfAnyNameIsFoundInTheCode(GameEngine engine, string file, bool oneByte)
    {
        GameProject game = Game with { Engine = engine, ProjectName = "Raid" };
        string[] files = ["Example.exe", "Example_Data/a", file];
        byte[] code = [1, .. (oneByte ? System.Text.Encoding.UTF8 : System.Text.Encoding.Unicode).GetBytes("-telemetrySessions="), 2];
        ReleaseRules.Unfit(game, files, false, each => each == file ? code : []).Should().Contain("telemetry (" + file + ")");
        ReleaseRules.Unfit(game, files, false, Nothing).Should().BeNull();
    }
}
