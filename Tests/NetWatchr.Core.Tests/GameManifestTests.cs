using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary>A game's netwatchr.json (0.18.0): what it turns on, and what a mistake in it says.</summary>
public sealed class GameManifestTests
{
    private const string Settings = "PlayerSettings:\n  companyName: Odd Acre Studios\n  productName: Example Game\n  bundleVersion: 0.1.0\n";

    [Fact]
    public void AManifestNamesItsRulesToolingAndWindow()
    {
        (GameManifest? manifest, string? problem) = GameManifest.Parse("""
            {
              // Comments and trailing commas are fine: people write this file by hand.
              "checks": ["confirmed", "same-world",],
              "tooling": "OddAcre.Example.Tooling",
              "window": { "width": 1920, "height": 1080 }
            }
            """);
        problem.Should().BeNull();
        manifest!.Checks.Should().BeEquivalentTo(["confirmed", "same-world"]);
        (manifest.Tooling, manifest.WindowWidth, manifest.WindowHeight).Should().Be(("OddAcre.Example.Tooling", 1920, 1080));
    }

    [Fact]
    public void AnEmptyManifestMeansTheDefaults()
    {
        GameManifest manifest = GameManifest.Parse("{}").Manifest!;
        (manifest.Checks.Count, manifest.Tooling, manifest.WindowWidth, manifest.WindowHeight).Should().Be((0, (string?)null, 1600, 900));
    }

    /// <summary><b>What breaks if this fails:</b> a misspelled rule is silently never checked.</summary>
    [Theory]
    [InlineData("""{"checks": ["confirmd"]}""", "unknown check rule 'confirmd'")]
    [InlineData("""{"checks": "confirmed"}""", "checks must be a list")]
    [InlineData("""{"tooling": ""}""", "tooling must be a namespace")]
    [InlineData("""{"window": {"width": 10, "height": 900}}""", "window must be")]
    [InlineData("""{"singlePlayer": "alone"}""", "singlePlayer can only be")]
    [InlineData("""{"singlePlayer": true}""", "singlePlayer can only be")]
    [InlineData("[]", "must be one JSON object")]
    [InlineData("{", "isn't JSON")]
    public void AMistakeSaysWhatsWrong(string json, string said) =>
        GameManifest.Parse(json).Problem.Should().Contain(said);

    [Fact]
    public void AGameSaysItsSinglePlayerIsOnAServer()
    {
        GameManifest.Parse("""{"singlePlayer": "server"}""").Manifest!.SinglePlayerOnServer.Should().BeTrue();
        GameManifest.Parse("{}").Manifest!.SinglePlayerOnServer.Should().BeFalse("other games run by themselves");
    }

    [Fact]
    public void AGameReadsItsManifestAndItsToolingWinsOverTheAssemblies()
    {
        GameProject game = GameProjectReader.Read("f", "m_EditorVersion: 6000.7.0f1", Settings, """{"dependencies":{}}""",
            ["OddAcre.Other.Telemetry"], """{"checks": ["confirmed"], "tooling": "OddAcre.Example.Tooling"}""").Game!;
        game.Tooling.Should().Be("OddAcre.Example.Tooling");
        game.Manifest.Checks.Should().Equal("confirmed");
        GameProjectReader.Read("f", "m_EditorVersion: 6000.7.0f1", Settings, null, null, """{"checks": ["nope"]}""").Problem
            .Should().Contain("unknown check rule");
    }
}
