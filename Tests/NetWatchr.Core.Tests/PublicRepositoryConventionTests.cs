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

/// <summary>
/// Nothing authored is ignored by git: an ignore rule meant for data (sessions/) once matched Src/.../Sessions/ on
/// Windows, and the session model never reached CI. Local only: a clone in CI holds only committed files.
/// </summary>
public sealed class IgnoredSourceConventionTests
{
    [Fact]
    public void NoAuthoredFileIsIgnoredByGit()
    {
        string[] files = RepositoryFiles.Authored().Select(f => Path.GetRelativePath(RepositoryPaths.Root, f)).ToArray();
        var start = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = RepositoryPaths.Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (string argument in new[] { "check-ignore", "--stdin" })
            start.ArgumentList.Add(argument);
        using System.Diagnostics.Process git = System.Diagnostics.Process.Start(start)!;
        git.StandardInput.Write(string.Join("\n", files) + "\n");
        git.StandardInput.Close();
        string ignored = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        ignored.Trim().Should().BeEmpty("these are source files git would leave out of every commit");
    }
}
