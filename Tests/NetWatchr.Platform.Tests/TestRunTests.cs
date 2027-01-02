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
        await _workspace.RunEditorAsync(script, ["A|B>C"], TestContext.Current.CancellationToken);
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
