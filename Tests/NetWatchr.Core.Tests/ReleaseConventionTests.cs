using System.Text.RegularExpressions;

namespace NetWatchr.Core.Tests;

/// <summary>What the release workflow and the local packing script must keep doing, since neither runs in the tests.</summary>
public sealed class ReleaseConventionTests
{
    private static string Read(string file) => File.ReadAllText(RepositoryPaths.Resolve(file)).ReplaceLineEndings("\n");

    /// <summary>
    /// <b>What breaks if this fails:</b> publishing the CLI stops with NETSDK1129, since it builds for two frameworks
    /// (pack.sh did, 2027-01-01).
    /// </summary>
    [Theory]
    [InlineData("scripts/pack.sh")]
    [InlineData(".github/workflows/ci.yml")]
    public void EveryPublishOfTheCliNamesItsFramework(string file)
    {
        string joined = Regex.Replace(Read(file), @"\\\n\s*", " ");
        string[] publishes = joined.Split('\n').Where(line => line.Contains("dotnet publish Src/NetWatchr.Cli/", StringComparison.Ordinal)).ToArray();
        publishes.Should().NotBeEmpty().And.OnlyContain(line => line.Contains("--framework ", StringComparison.Ordinal));
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> GitHub being out of reach for a moment reads as "not released yet", and a version
    /// that is already out is built and released again (2027-01-01).
    /// </summary>
    [Fact]
    public void OnlyAMissingReleaseCountsAsNotReleasedYet()
    {
        string ci = Read(".github/workflows/ci.yml");
        ci.Should().Contain("*\"release not found\"*");
        ci.Should().NotMatchRegex(@"gh release view[^\n]*>/dev/null 2>&1", "that hides which error it was");
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> a newer push stops a build that is already running, or every push in a row is
    /// built in full (Matt, 2027-01-01).
    /// </summary>
    [Fact]
    public void ANewerPushReplacesOnlyABuildThatHasntStarted()
    {
        string ci = Read(".github/workflows/ci.yml");
        ci.Should().Contain("\nconcurrency:\n  group: ci-${{ github.ref }}\n  cancel-in-progress: false\n");
        ci.Should().Contain("\n    concurrency: release\n", "the release job has its own group");
    }
}
