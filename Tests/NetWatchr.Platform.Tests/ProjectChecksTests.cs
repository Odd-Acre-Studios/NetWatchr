using System.Diagnostics;
using NetWatchr.Core.Projects;

namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if these fail:</b> a check reads the wrong files of a project, or none, and says all is well.</summary>
public sealed class ProjectChecksTests : IDisposable
{
    private const string Wrong = "col" + "our";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    public ProjectChecksTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        foreach (string file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>NetWatchr is held to its own check.</summary>
    [Fact]
    public void ThisRepositoryIsUsEnglish()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "NetWatchr.slnx")))
            root = Path.GetDirectoryName(root)!;
        (IReadOnlyList<Misspelling> found, int files, string? problem) = ProjectChecks.Spelling(root);
        problem.Should().BeNull();
        files.Should().BeGreaterThan(100);
        found.Should().BeEmpty();
    }

    [Fact]
    public void FilesGitHasOrWouldAddAreReadAndIgnoredOrDeletedOnesAreNot()
    {
        Git("init", "-q");
        Write(".gitignore", "Library/\n");
        Write("Library/a.md", Wrong);
        Write("gone.md", Wrong);
        Write("kept \u00e9.md", "fine\n" + Wrong);
        Git("add", "-A");
        File.Delete(Path.Combine(_folder, "gone.md"));
        Write("new.cpp", Wrong);
        ProjectChecks.Spelling(_folder).Found.Should().BeEquivalentTo(
            [new Misspelling("kept \u00e9.md", 2, Wrong, "color"), new Misspelling("new.cpp", 1, Wrong, "color")]);
    }

    [Fact]
    public void AFolderThatCannotBeCheckedFails()
    {
        ProjectChecks.Spelling(Path.Combine(_folder, "none")).Problem.Should().Contain("doesn't exist");
        Git("init", "-q");
        ProjectChecks.Spelling(_folder).Problem.Should().Contain("no files to check");
        ProjectChecks.Architecture(_folder).Problem.Should().Contain("isn't a Unity or Unreal project");
        Write("ProjectSettings/ProjectVersion.txt", "");
        ProjectChecks.Architecture(_folder).Problem.Should().Contain("architecture/modules.json is missing");
    }

    [Fact]
    public void AGamesPartsAreReadFromItsFiles()
    {
        Git("init", "-q");
        Write("Game.uproject", "{}");
        Write("architecture/modules.json", """{"modules":[{"name":"GameCore","role":"contracts"},{"name":"Game","role":"composition","mayReference":["GameCore"]}]}""");
        Write("Source/GameCore/GameCore.Build.cs", "");
        Write("Source/Game/Game.Build.cs", "\"Engine\", \"GameCore\"");
        (ArchitectureResult? result, string? problem) = ProjectChecks.Architecture(_folder);
        problem.Should().BeNull();
        result!.Problems.Should().BeEmpty();
        result.Parts.Should().Be(2);
        Write("Source/GameCore/GameCore.Build.cs", "\"Game\"");
        ProjectChecks.Architecture(_folder).Result!.Problems.Should().Contain(each => each.Contains("'GameCore' (contracts) references 'Game'", StringComparison.Ordinal));
    }

    /// <summary><b>What breaks if this fails:</b> a compiler gone wrong takes the whole machine, as one did on 2026-12-27.</summary>
    [Fact]
    public async Task ARealCompilerThatGoesWrongIsStopped()
    {
        List<LimitProof> proofs = [];
        await BuildLimitsCheck.RunAsync(proofs.Add, TestContext.Current.CancellationToken);
        if (proofs.Any(each => each.What.StartsWith("there is no C++ compiler", StringComparison.Ordinal)))
            Assert.Skip("This computer has no C++ compiler.");
        proofs.Should().HaveCount(7).And.OnlyContain(each => each.Holds);
    }

    private void Write(string path, string text)
    {
        string full = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private void Git(params string[] arguments)
    {
        ProcessStartInfo start = new("git") { WorkingDirectory = _folder, UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process git = Process.Start(start)!;
        git.WaitForExit();
        git.ExitCode.Should().Be(0);
    }
}
