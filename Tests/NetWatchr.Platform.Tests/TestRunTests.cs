using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if these fail:</b> a game's tests can't be run or read on a real computer, or a crash's log is lost in CI.</summary>
public sealed class TestRunTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
    private readonly UnityWorkspace _workspace = new();

    public TestRunTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A test filter is often a pattern such as A|B, and the command goes through Windows' shell.</summary>
    [Fact]
    public async Task AnArgumentWithAPipeStaysOneArgument()
    {
        string script = Path.Combine(_folder, "say.cmd");
        await File.WriteAllTextAsync(script, "@echo off\r\n>\"%~dp0said.txt\" echo(%1\r\n", TestContext.Current.CancellationToken);
        await _workspace.RunEditorAsync(script, ["A|B>C"], null, TestContext.Current.CancellationToken);
        (await File.ReadAllTextAsync(Path.Combine(_folder, "said.txt"), TestContext.Current.CancellationToken)).Trim().Should().Be("\"A|B>C\"");
    }

    [Fact]
    public async Task AProgramRunsInItsFolderAndWhatItPrintsComesBack()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, "say.cmd"), "@echo off\r\ncd\r\necho wrong 1>&2\r\nexit /b 3\r\n", TestContext.Current.CancellationToken);
        (int exitCode, string output) = await _workspace.RunForTextAsync("cmd", ["/c", Path.Combine(_folder, "say.cmd")], _folder, TestContext.Current.CancellationToken);
        exitCode.Should().Be(3);
        output.Should().Contain(Path.GetFileName(_folder)).And.Contain("wrong");
        (await _workspace.RunForTextAsync("netwatchr-no-such-tool", [], _folder, TestContext.Current.CancellationToken)).Output.Should().Contain("isn't installed");
    }

    [Fact]
    public void AFileInUseIsNotDeletedAndAMissingOneIsFine()
    {
        string log = Path.Combine(_folder, "a.log");
        _workspace.DeleteFile(Path.Combine(_folder, "none", "a.log")).Should().BeTrue();
        using (FileStream open = new(log, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            _workspace.DeleteFile(log).Should().BeFalse();
            _workspace.IsInUse(log).Should().BeTrue();
        }
        _workspace.IsInUse(log).Should().BeFalse();
        _workspace.IsInUse(Path.Combine(_folder, "none", "a.log")).Should().BeFalse();
        _workspace.DeleteFile(log).Should().BeTrue();
        File.Exists(log).Should().BeFalse();
    }

    [Fact]
    public async Task ACompileGetsTheVariablesItNeeds()
    {
        string script = Path.Combine(_folder, "say.cmd");
        await File.WriteAllTextAsync(script, "@echo off\r\n>\"%~dp0said.txt\" echo(%NETWATCHR_TEST%\r\n", TestContext.Current.CancellationToken);
        await _workspace.CompileAsync(script, [], CompileLimits.Ours, new Dictionary<string, string> { ["NETWATCHR_TEST"] = "E:\\Linux" }, TestContext.Current.CancellationToken);
        (await File.ReadAllTextAsync(Path.Combine(_folder, "said.txt"), TestContext.Current.CancellationToken)).Trim().Should().Be("E:\\Linux");
    }

    /// <summary><b>What breaks if this fails:</b> a file of an older build stays in a release, or a player's saves beside the game are deleted.</summary>
    [Fact]
    public void AFolderBecomesTheSameAsAnotherButKeepsItsSaves()
    {
        string from = Path.Combine(_folder, "from"), to = Path.Combine(_folder, "to");
        foreach ((string path, string text) in new[] { ("from/a.txt", "new"), ("from/in/b.txt", "b"), ("from/Saved/log.txt", "not this"), ("to/a.txt", "old"), ("to/old/c.txt", "c"), ("to/Game/Saved/save.txt", "mine") })
        {
            string file = Path.Combine(_folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
        _workspace.MirrorFolder(from, to, ["Saved"]).Should().Be(4);
        Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).Select(each => Path.GetRelativePath(to, each).Replace('\\', '/')).Order(StringComparer.Ordinal)
            .Should().Equal("Game/Saved/save.txt", "a.txt", "in/b.txt");
        File.ReadAllText(Path.Combine(to, "a.txt")).Should().Be("new");

        File.WriteAllText(Path.Combine(from, "a.txt"), "newer");
        using (new FileStream(Path.Combine(to, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            _workspace.MirrorFolder(from, to, []).Should().BeNull();
        using (new FileStream(Path.Combine(to, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            _workspace.MoveFolder(to, Path.Combine(_folder, "moved")).Should().BeFalse();
        _workspace.MoveFolder(to, Path.Combine(_folder, "moved")).Should().BeTrue();
    }

    [Fact]
    public void TheLastChangeIsTheNewestFileEvenOneThatOnlyJustGotHere()
    {
        string old = Path.Combine(_folder, "in", "old.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, "");
        File.SetLastWriteTimeUtc(old, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        (string path, DateTimeOffset at) = _workspace.LastChange([Path.Combine(_folder, "in"), Path.Combine(_folder, "none")])!.Value;
        path.Should().Be(old);
        at.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        _workspace.LastChange([Path.Combine(_folder, "none")]).Should().BeNull();
    }

    /// <summary><b>What breaks if this fails:</b> a server is built again for what the last build of the editor wrote into a plugin.</summary>
    [Fact]
    public void WhatABuildWritesIntoAPluginIsNoChange()
    {
        string plugin = Path.Combine(_folder, "Plugins", "Kit");
        foreach (string each in new[] { "Source/Kit.cpp", "Binaries/Win64/Kit.dll", "Intermediate/Build/Kit.gen.cpp" })
        {
            string file = Path.Combine(plugin, each);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(each.StartsWith("Source", StringComparison.Ordinal) ? 1 : 2));
        }
        _workspace.LastChange([Path.Combine(_folder, "Plugins")])!.Value.Path.Should().EndWith("Kit.cpp").And.NotContain("Intermediate");
    }

    [Fact]
    public void InCiLogsAreFoldedAndCrashesPutWhereTheWorkflowUploadsThem()
    {
        string log = Path.Combine(_folder, "test-EditMode.log"), temporary = Path.Combine(_folder, "temp");
        File.WriteAllText(log, "one\ntwo\n");
        StringWriter said = new() { NewLine = "\n" };
        BuildServer.Show([log, Path.Combine(_folder, "none.log")], [log], temporary, said);
        said.ToString().Should().StartWith("::group::test-EditMode.log\none\ntwo\n::endgroup::\n::warning title=");
        File.ReadAllText(Path.Combine(temporary, UnityRunner.CrashFolder, "test-EditMode.log")).Should().Be("one\ntwo\n");
    }
}
