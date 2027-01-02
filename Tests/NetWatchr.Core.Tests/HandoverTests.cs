using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a release holds what its makers keep, a check runs without the game's own rules, or a handover lands outside the shared folder.</summary>
public sealed class HandoverTests
{
    private static readonly GameProject Unity = new("G", "Example", "", "0.1.0", "6000.7.0f1", true);
    private static readonly GameProject Unreal = new("G", "Example", "", "0.1.0", "5.9", true) { Engine = GameEngine.Unreal, ProjectName = "Raid" };

    [Theory]
    [InlineData(null, "a/b", "1", "CI_HANDOFF")]
    [InlineData("S", null, "1", "GITHUB_REPOSITORY")]
    [InlineData("S", "../b", "1", "GITHUB_REPOSITORY")]
    [InlineData("S", "a/..", "1", "GITHUB_REPOSITORY")]
    [InlineData("S", "a/b/c", "1", "GITHUB_REPOSITORY")]
    [InlineData("S", "a/b", "..", "GITHUB_RUN_ID")]
    public void WhatCiMustSayIsNamed(string? shared, string? repository, string? run, string named) =>
        Handover.Place(shared, repository, run, HandoverFor.Check).Problem.Should().Contain(named);

    [Fact]
    public void EachKindHasItsOwnPlaceInTheRun()
    {
        Handover.Place("S", "Odd/Game.One", "12", HandoverFor.Check).Folder.Should().Be(Path.Combine("S", "Odd_Game.One", "12-check"));
        Handover.Place("S", "Odd/Game.One", "12", HandoverFor.Release).Folder.Should().Be(Path.Combine("S", "Odd_Game.One", "12-release"));
        new[] { "12", "12-check", "12-win64" }.Should().OnlyContain(each => Handover.IsHandover(each));
        new[] { "keep", "12 a", "a12" }.Should().NotContain(each => Handover.IsHandover(each));
    }

    /// <summary>Without its netwatchr.json a game's own rules aren't checked, and nobody notices.</summary>
    [Fact]
    public void ACheckGetsTheBuildsAndWhatNetWatchrReads()
    {
        Handover.Parts(Unity, HandoverFor.Check).Should().Contain(["Build/LinuxServer", "Build/LinuxClient", "netwatchr.json", "Packages/manifest.json"]);
        Handover.Parts(Unreal, HandoverFor.Check).Should().Contain(["Build/LinuxServer", "netwatchr.json", "Raid.uproject"]).And.NotContain("Build/LinuxClient");
        Handover.Parts(Unity, HandoverFor.Release).Should().Equal("Build/Win64");
        Handover.Parts(Unreal, HandoverFor.Release).Should().Equal("Build/Release");
    }

    [Theory]
    [InlineData("Example_Data/a.dll", true)]
    [InlineData("Example_BurstDebugInformation_DoNotShip/a.txt", false)]
    [InlineData("Example_BackUpThisFolder_ButDontShipItWithYourGame/a/b.cpp", false)]
    [InlineData("Example.debug", false)]
    public void WhatItsMakersKeepStays(string path, bool ships) => Handover.Ships(path).Should().Be(ships);

    [Theory]
    [InlineData("Build/LinuxServer/Example.x86_64", true)]
    [InlineData("Build/LinuxServer/run.sh", true)]
    [InlineData("Build/LinuxServer/Raid/Binaries/Linux/RaidServer", true)]
    [InlineData("Build/LinuxServer/Raid/Binaries/Linux/lib.so", false)]
    [InlineData("netwatchr.json", false)]
    public void ProgramsMayRunOnLinux(string path, bool program) => Handover.IsProgram(path).Should().Be(program);

    [Fact]
    public void TheListIsTheSameWhateverTheOrderAndSaysWhatDiffers()
    {
        string list = Handover.List([("b", "2"), ("a", "1"), ("B", "3")]);
        list.Should().Be("3  B\n1  a\n2  b").And.Be(Handover.List([("a", "1"), ("B", "3"), ("b", "2")]));
        Handover.HashOf("abc").Should().Be("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        Handover.Differences(list, list).Should().BeEmpty();
        Handover.Differences(list, Handover.List([("a", "9"), ("B", "3"), ("b", "2")])).Should().Equal("tested: 1  a", "found:  9  a");
        Handover.Differences("", string.Join('\n', Enumerable.Range(0, 30))).Should().HaveCount(11).And.EndWith("and 21 more");
    }
}
