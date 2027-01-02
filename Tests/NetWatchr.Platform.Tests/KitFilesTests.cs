using System.Text.Json;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

public sealed class KitFilesTests : IDisposable
{
    private readonly string _game = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    private string Kit => KitFiles.Unity.FolderIn(_game);

    private static string Source
    {
        get
        {
            DirectoryInfo? at = new(AppContext.BaseDirectory);
            while (at is not null && !File.Exists(Path.Combine(at.FullName, "NetWatchr.slnx")))
                at = at.Parent;
            return Path.Combine(at!.FullName, "Kits", "Unity", "com.oddacre.netwatchr");
        }
    }

    public KitFilesTests() => Directory.CreateDirectory(_game);

    public void Dispose() => Directory.Delete(_game, recursive: true);

    /// <summary>
    /// <b>What breaks if this fails:</b> a game gets half a kit. The build took <c>GameKit.cs.meta</c> for a Czech translation and left
    /// such files out (2027-01-02), which gives every game other ids for them.
    /// </summary>
    [Fact]
    public void TheProgramCarriesEveryFileOfTheKit() => KitFiles.Unity.Names.Should().BeEquivalentTo(
        Directory.EnumerateFiles(Source, "*", SearchOption.AllDirectories).Select(each => Path.GetRelativePath(Source, each).Replace('\\', '/')));

    [Fact]
    public void EveryFileHasItsUnityIdAndNoTwoShareOne()
    {
        List<string> files = KitFiles.Unity.Names.Where(each => !each.EndsWith(".meta", StringComparison.Ordinal)).ToList();
        KitFiles.Unity.Names.Should().Contain(files.Select(each => each + ".meta"));
        Directory.EnumerateFiles(Source, "*.meta", SearchOption.AllDirectories).Select(each => File.ReadAllLines(each)[1]).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void TheVersionIsTheSameInThePackageAndInTheCode() =>
        File.ReadAllText(Path.Combine(Source, "Runtime", "GameKit.cs")).Should().Contain("Version = \"" + KitFiles.Unity.Version + "\"");

    [Fact]
    public void AnInstalledKitIsFoundAndChecked()
    {
        KitFiles.Unity.IsIn(_game).Should().BeFalse();
        KitFiles.Unity.Problems(_game).Should().ContainSingle().Which.Should().Contain("isn't in this game");
        KitFiles.Unity.Install(_game).Should().BeNull();
        KitFiles.Unity.Install(_game).Should().BeNull("a second time changes nothing");
        KitFiles.Unity.IsIn(_game).Should().BeTrue();
        KitFiles.Unity.Problems(_game).Should().BeEmpty();
    }

    [Fact]
    public void AKitChangedInAGameFailsTheCheckButLineEndsDont()
    {
        KitFiles.Unity.Install(_game);
        string hands = Path.Combine(Kit, "Runtime", "Hands.cs");
        File.WriteAllText(hands, File.ReadAllText(hands).ReplaceLineEndings("\r\n"));
        KitFiles.Unity.Problems(_game).Should().BeEmpty("git writes Windows' line ends on Windows");

        File.AppendAllText(hands, "// ours");
        File.Delete(Path.Combine(Kit, "Runtime", "Words.cs"));
        File.WriteAllText(Path.Combine(Kit, "Runtime", "Extra.cs"), "");
        KitFiles.Unity.Problems(_game).Should().Equal("Runtime/Hands.cs was changed.", "Runtime/Words.cs is missing.", "Runtime/Extra.cs isn't the kit's.");
    }

    [Fact]
    public void AnInstallNeverDeletesWhatIsntTheKits()
    {
        KitFiles.Unity.Install(_game);
        string theirs = Path.Combine(Kit, "Runtime", "Extra.cs");
        File.WriteAllText(theirs, "theirs");
        KitFiles.Unity.Install(_game).Should().Contain("Runtime/Extra.cs").And.Contain("aren't the kit's");
        File.ReadAllText(theirs).Should().Be("theirs");
    }

    [Fact]
    public void AnOlderKitIsNamedAndItsOldFilesGo()
    {
        KitFiles.Unity.Install(_game);
        string package = Path.Combine(Kit, "package.json");
        File.WriteAllText(package, JsonSerializer.Serialize(new { version = "0.0.9" }));
        File.WriteAllText(Path.Combine(Kit, "Runtime", "Old.cs"), "");
        File.AppendAllText(Path.Combine(Kit, ".installed"), "Runtime/Old.cs\n");
        KitFiles.Unity.Problems(_game).Should().ContainSingle().Which.Should().Contain("0.0.9").And.Contain(KitFiles.Unity.Version);
        KitFiles.Unity.Install(_game).Should().BeNull();
        File.Exists(Path.Combine(Kit, "Runtime", "Old.cs")).Should().BeFalse();
        KitFiles.Unity.Problems(_game).Should().BeEmpty();
    }

    /// <summary><b>What breaks if this fails:</b> an Unreal game gets half a kit, or its check fails once Unreal compiled the plugin beside its code.</summary>
    [Fact]
    public void TheUnrealKitIsInstalledAndCheckedTheSameWay()
    {
        string source = Path.Combine(Source, "..", "..", "Unreal", "OddAcreNetWatchr");
        KitFiles kit = KitFiles.For(GameEngine.Unreal)!;
        kit.Names.Should().BeEquivalentTo(Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Select(each => Path.GetRelativePath(source, each).Replace('\\', '/')));
        kit.Install(_game).Should().BeNull();
        string folder = Path.Combine(_game, "Plugins", "OddAcreNetWatchr");
        kit.FolderIn(_game).Should().Be(folder);
        Directory.CreateDirectory(Path.Combine(folder, "Binaries", "Win64"));
        File.WriteAllText(Path.Combine(folder, "Binaries", "Win64", "UnrealEditor-OddAcreNetWatchr.dll"), "");
        kit.IsIn(_game).Should().BeTrue();
        kit.Problems(_game).Should().BeEmpty();
        kit.Install(_game).Should().BeNull("what Unreal made of it is no file of somebody's own");

        string plugin = Path.Combine(folder, "OddAcreNetWatchr.uplugin");
        File.WriteAllText(plugin, File.ReadAllText(plugin).Replace(kit.Version, "0.0.9", StringComparison.Ordinal));
        kit.Problems(_game).Should().ContainSingle().Which.Should().Contain("0.0.9").And.Contain(kit.Version);
        KitFiles.For(GameEngine.Godot).Should().BeNull();
    }

    [Fact]
    public void AGameWithTheKitIsLookedAtForTheKitsTelemetry()
    {
        GameProject game = new(_game, "P", "C", "1", "6000.0.0f1", Networked: false);
        (game with { HasKit = true }).TelemetryAssembly.Should().Be(GameProject.KitAssembly);
        game.TelemetryAssembly.Should().EndWith(".Telemetry");
    }
}
