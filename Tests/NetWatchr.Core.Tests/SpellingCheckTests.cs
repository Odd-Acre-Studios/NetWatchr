using NetWatchr.Core.Projects;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> British spellings get into a project, or a check that stopped looking says all is well.</summary>
public sealed class SpellingCheckTests
{
    // Built from halves, so that this file passes the check itself.
    private const string Wrong = "col" + "our";

    private static readonly SpellingCheck s_check = new(SpellingCheck.Parse("# a list\n\n" + Wrong + " color\r\ncancel" + "led canceled\n"));

    [Fact]
    public void TheListNetWatchrCarriesNeverShrinks() =>
        SpellingCheck.Ours.Words.Should().BeGreaterThanOrEqualTo(242, "the list is only ever added to; raise this when words are added, and never lower it");

    [Fact]
    public void AWholeWordIsFoundWhateverItsCase() =>
        s_check.Find("a.cs", ["fine", "The Col" + "our and the " + Wrong + "s, " + Wrong + "."]).Should().Equal(
            new Misspelling("a.cs", 2, "Col" + "our", "color"), new Misspelling("a.cs", 2, Wrong, "color"));

    [Fact]
    public void AThirdPartysNameIsSkippedOnlyAsItIsWritten()
    {
        const string name = "cancel" + "led";
        s_check.Find("ci.yml", ["if: " + name + "()"]).Should().BeEmpty();
        s_check.Find("ci.yml", ["if: " + name, "if: Cancel" + "led()"]).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("Source/Game/Private/A.cpp", true)]
    [InlineData("Source/Game/Public/A.h", true)]
    [InlineData("scripts/make.py", true)]
    [InlineData("Assets/A.cs", true)]
    [InlineData("Tests/CLAUDE.md", true)]
    [InlineData("CLAUDE.md", false)]
    [InlineData("conventions/us-english-words.txt", false)]
    [InlineData("Packages/packages-lock.json", false)]
    [InlineData("Assets/ThirdParty/Steam/A.cs", false)]
    [InlineData("ThirdParty/A.cs", false)]
    [InlineData("Assets/NotThirdParty/A.cs", true)]
    [InlineData("Assets/A.png", false)]
    public void OnlyOurOwnTextIsRead(string path, bool read) => SpellingCheck.Reads(path).Should().Be(read);

    [Theory]
    [InlineData("one\n", "*:1: expected*")]
    [InlineData("a b\nA c\n", "*:2: 'A' is listed twice")]
    public void AListThatIsWrongIsRefused(string list, string why) =>
        FluentActions.Invoking(() => SpellingCheck.Parse(list)).Should().Throw<FormatException>().WithMessage(why);
}
