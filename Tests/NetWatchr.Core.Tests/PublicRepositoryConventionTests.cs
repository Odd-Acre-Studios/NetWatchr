namespace NetWatchr.Core.Tests;

/// <summary>
/// This repository is public (installed copies read its releases without a token), so what keeps secrets
/// and personal details out of it must not quietly go missing: the gitleaks rules, the hook that runs them
/// before each commit, and CI's scan of the whole history.
/// </summary>
public sealed class PublicRepositoryConventionTests
{
    [Theory]
    [InlineData("useDefault = true")]
    [InlineData("id = \"non-placeholder-url\"")]
    [InlineData("id = \"user-folder-path\"")]
    [InlineData("id = \"lan-address\"")]
    [InlineData("id = \"email-address\"")]
    public void TheGitleaksConfigKeepsEveryRule(string rule) =>
        File.ReadAllText(RepositoryPaths.Resolve(".gitleaks.toml")).Should().Contain(rule);

    [Fact]
    public void ThePreCommitHookRunsGitleaksOnTheStagedChanges() =>
        File.ReadAllText(RepositoryPaths.Resolve(".githooks/pre-commit"))
            .Should().Contain("gitleaks git --staged").And.Contain("--config .gitleaks.toml");

    [Fact]
    public void CiScansTheWholeHistory()
    {
        string ci = File.ReadAllText(RepositoryPaths.Resolve(".github/workflows/ci.yml"));
        ci.Should().Contain("fetch-depth: 0").And.Contain("gitleaks git . --config .gitleaks.toml");
    }

    [Fact]
    public void TheLicenseIsOddAcreStudiosMit()
    {
        string license = File.ReadAllText(RepositoryPaths.Resolve("LICENSE"));
        license.Should().StartWith("MIT License").And.Contain("Copyright (c) 2026 Odd Acre Studios");
    }

    [Fact]
    public void UpdatesReadThisRepositorysReleases() =>
        File.ReadAllText(RepositoryPaths.Resolve("Src/NetWatchr.Platform/VelopackUpdater.cs"))
            .Should().Contain("\"https://github.com/Odd-Acre-Studios/NetWatchr\"");
}
