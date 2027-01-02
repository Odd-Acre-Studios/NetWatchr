using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a version that exists is asked for again and never ships, or the rest of a game's settings changes with it.</summary>
public sealed class VersionBumpTests
{
    private const string Unity = "PlayerSettings:\r\n  productName: 1.2.3\r\n  bundleVersion: 0.1.9\r\n  AndroidBundleVersionCode: 1\r\n";
    private const string Unreal = "[/Script/EngineSettings.GeneralProjectSettings]\nProjectID=1\nProjectVersion=0.1.9\nProjectName=A\n";

    [Theory]
    [InlineData(VersionPart.Patch, null, "0.1.10")]
    [InlineData(VersionPart.Minor, null, "0.2.0")]
    [InlineData(VersionPart.Major, null, "1.0.0")]
    [InlineData(VersionPart.Patch, "0.3.1", "0.3.1")]
    public void TheNextVersion(VersionPart part, string? exact, string next) =>
        VersionBump.Next("0.1.9", part, exact, ["v0.1.8", "v0.1.9", "nightly"]).Should().Be((next, null));

    [Theory]
    [InlineData("0.1.9", "isn't higher than the version now")]
    [InlineData("0.1.8", "isn't higher than the version now")]
    [InlineData("0.2", "isn't major.minor.patch")]
    [InlineData("v0.2.0", "isn't major.minor.patch")]
    [InlineData("0.02.0", "isn't major.minor.patch")]
    [InlineData("0.2.0", "was released already")]
    [InlineData("0.1.10", "isn't higher than the last release, 0.2.0")]
    public void AVersionThatCannotShipIsRefused(string exact, string why)
    {
        (string? next, string? problem) = VersionBump.Next("0.1.9", VersionPart.Patch, exact, ["v0.1.9", "v0.2.0"]);
        next.Should().BeNull();
        problem.Should().Contain(why);
    }

    [Theory]
    [InlineData(GameEngine.Unity, Unity)]
    [InlineData(GameEngine.Unreal, Unreal)]
    public void OnlyTheVersionsOwnLineChanges(GameEngine engine, string settings)
    {
        VersionBump.Current(engine, settings).Should().Be("0.1.9");
        VersionBump.Replace(engine, settings, "0.2.0").Should().Be(settings.Replace("0.1.9", "0.2.0", StringComparison.Ordinal));
        VersionBump.Current(engine, settings.Replace("0.1.9", "1.0", StringComparison.Ordinal)).Should().BeNull();
        VersionBump.Current(engine, "").Should().BeNull();
    }

    [Fact]
    public void TagsAreReadFromWhatGitPrints() =>
        VersionBump.Tags("abc\trefs/tags/v0.1.0\ndef\trefs/tags/v0.2.0\nfed\trefs/tags/v0.2.0^{}\n").Should().Equal("v0.1.0", "v0.2.0");
}
