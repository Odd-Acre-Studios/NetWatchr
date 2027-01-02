using System.Text.Json;
using NetWatchr.Core.Projects;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a game's parts grow into each other, and nobody is told.</summary>
public sealed class ArchitectureCheckTests
{
    private const string NotAllowed = "which its mayReference list";

    /// <summary>A part of a game: its name, its role, what it uses, and what it belongs to.</summary>
    private sealed record Part(string Name, string Role, string[] Uses, string Of = "", bool Display = false, string[]? May = null);

    private static readonly Part[] s_modules =
    [
        new("Contracts", "contracts", []),
        new("Items", "module", ["Contracts"]),
        new("Combat", "module", ["Contracts"]),
        new("Kit", "presentation-kit", ["Contracts"]),
        new("Views", "presentation", ["Contracts", "Kit"]),
        new("Testing", "tooling", []),
        new("Game", "composition", ["Contracts", "Items", "Combat", "Views", "Kit"]),
        new("Items.Tests", "tests", ["Items", "Contracts", "Testing"], "Items"),
        new("Game.Tests", "tests", ["Game", "Items", "Testing"], "Game"),
    ];

    private static readonly Part[] s_layers =
    [
        new("Contracts", "contracts", []),
        new("Saving", "rules", ["Contracts"]),
        new("Combat", "gameplay", ["Contracts", "Saving"]),
        new("Interface", "presentation", ["Contracts", "Saving", "Combat"]),
        new("Game", "composition", ["Contracts", "Saving", "Combat", "Interface"]),
        new("Combat.Tests", "tests", ["Combat", "Saving"], "Combat"),
    ];

    private static readonly Part[] s_split =
    [
        new("Contracts", "contracts", []),
        new("Items", "module", ["Contracts"]),
        new("Views", "presentation", ["Contracts"]),
        new("Debug", "tooling", ["Contracts", "Unity.InputSystem"], Display: true),
        new("Game", "composition", ["Contracts", "Items"]),
        new("Game.Server", "composition-server", ["Game", "Items"]),
        new("Game.Client", "composition-client", ["Game", "Items", "Views", "Debug", "Unity.InputSystem"]),
        new("Game.Tests", "tests", ["Game", "Game.Server", "Game.Client", "Views"], "Game"),
    ];

    [Fact]
    public void AGameOfModulesOneOfLayersAndOneWithAServerOfItsOwnPass()
    {
        foreach (Part[] game in new[] { s_modules, s_layers, s_split })
            Check(game).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Items", "Combat", "a part with the role module may use only: contracts")]
    [InlineData("Contracts", "Items", "contracts uses nothing of the game's own")]
    [InlineData("Views", "Items", "a part with the role presentation may use only")]
    [InlineData("Kit", "Views", "a part with the role presentation-kit may use only")]
    [InlineData("Items.Tests", "Combat", "it may use only 'G.Items'")]
    [InlineData("Game", "Items.Tests", "the composition root doesn't use editors or tests")]
    [InlineData("Game.Tests", "Items.Tests", "it may use only 'G.Game'")]
    public void ARolesRuleHoldsEvenWhenTheListAllowsMore(string from, string to, string rule) => Check(With(s_modules, from, to)).Should().Contain(rule).And.NotContain(NotAllowed);

    [Theory]
    [InlineData("Saving", "Combat")]
    [InlineData("Combat", "Interface")]
    [InlineData("Combat.Tests", "Interface")]
    public void ALayerUsesOnlyTheOnesBelow(string from, string to) => Check(With(s_layers, from, to)).Should().Contain("references 'G." + to + "'");

    [Theory]
    [InlineData("Game", "Views", "has a display")]
    [InlineData("Game.Server", "Debug", "has a display")]
    [InlineData("Game.Server", "Game.Client", "only its server part may use another part")]
    [InlineData("Game.Client", "Game.Server", "reaches the server over the network")]
    [InlineData("Items", "Unity.InputSystem", "that package needs a display")]
    [InlineData("Game.Server", "Unity.InputSystem.Extras", "that package needs a display")]
    public void WhatTheServerRunsHasNoDisplay(string from, string to, string rule) => Check(With(s_split, from, to)).Should().Contain(rule);

    [Fact]
    public void AReferenceTheListDoesNotAllowIsNamed() =>
        Check([.. s_modules.Select(each => each.Name == "Views" ? each with { May = ["Contracts"] } : each)]).Should().Be("Code/Views/Views.asmdef: 'G.Views' references 'G.Kit', " + NotAllowed
            + " in architecture/modules.json doesn't allow.");

    [Fact]
    public void ModulesAndLayersAreNotMixed() => Check([.. s_modules, new Part("Saving", "rules", ["Contracts"])]).Should().Contain("not both");

    [Fact]
    public void PartsThatUseEachOtherAreACycle() =>
        Check([.. s_modules.Select(each => each.Name switch { "Items" => Uses(each, "Combat"), "Combat" => Uses(each, "Items"), _ => each })]).Should().Contain("Cycle: G.Combat -> G.Items -> G.Combat");

    [Fact]
    public void RolesAreKnownAndTheOnesThereMustBeAreThere()
    {
        Check([.. s_modules, new Part("Extra", "modul", [])]).Should().Contain("unknown role 'modul'");
        Check([.. s_modules, new Part("Extra.Tests", "tests", [])]).Should().Contain("must name the one it belongs to");
        Check([.. s_modules, new Part("Game2", "composition", [])]).Should().Contain("exactly one must have the role 'composition' (found 2)");
        Check([.. s_split.Where(each => each.Name != "Game.Server")]).Should().Contain("exactly one must have the role 'composition-server' (found 0)");
    }

    /// <summary><b>What breaks if this fails:</b> NetWatchr's own kit, which goes into Packages/, fails every game it is put in.</summary>
    [Fact]
    public void OthersCodeIsFreeOnlyInItsOwnPlaces()
    {
        CodeFile[] theirs = [new("Packages/com.oddacre.netwatchr/Runtime/K.asmdef", """{"name":"OddAcre.NetWatchr.Kit"}"""), new("Assets/ThirdParty/S/S.asmdef", """{"name":"Steam"}""")];
        Check(s_modules, theirs).Should().BeEmpty();
        Check(s_modules, new CodeFile("Assets/S/S.asmdef", """{"name":"Steam"}""")).Should().Contain("belongs in a package or under ThirdParty/");
        Check(s_modules, new CodeFile("Assets/ThirdParty/S/S.asmdef", """{"name":"G.Hidden"}""")).Should().Contain("isn't declared");
        Check(s_modules, new CodeFile("Code/Items/More/M.asmref", "{}")).Should().Contain(".asmref files aren't allowed");
    }

    [Fact]
    public void WhatIsDeclaredIsThereAndWhereItSays()
    {
        string declaration = Declaration(s_modules);
        CodeFile[] files = Files(s_modules);
        Problems(ArchitectureCheck.Unity(declaration, files[1..])).Should().Contain("'G.Contracts' is declared but no .asmdef");
        Problems(ArchitectureCheck.Unity(declaration, [files[0] with { Path = "Code/Elsewhere/C.asmdef" }, .. files[1..]])).Should().Contain("is declared at 'Code/Contracts' but is in 'Code/Elsewhere'");
        Problems(ArchitectureCheck.Unity(declaration, [files[0], files[0] with { Path = "Code/Copy/C.asmdef" }, .. files[1..]])).Should().Contain("is also used by");
        Problems(ArchitectureCheck.Unity("{", files)).Should().Contain("isn't JSON");
        Problems(ArchitectureCheck.Unity("{}", files)).Should().Contain("'ours'");
        Problems(ArchitectureCheck.Unity("""{"ours":"G."}""", files)).Should().Contain("'assemblies' must list");
    }

    [Fact]
    public void AReferenceByGuidIsResolvedOrRefused()
    {
        CodeFile[] files = Files(s_modules);
        int items = Array.FindIndex(files, each => each.Path.Contains("/Items/", StringComparison.Ordinal)), combat = Array.FindIndex(files, each => each.Path.Contains("/Combat/", StringComparison.Ordinal));
        files[combat] = files[combat] with { Meta = "fileFormatVersion: 2\nguid: 0ABC12\n" };
        files[items] = files[items] with { Text = """{"name":"G.Items","references":["GUID:0abc12"]}""" };
        Problems(ArchitectureCheck.Unity(Declaration(s_modules), files)).Should().Contain("'G.Items' (module) references 'G.Combat'");
        files[items] = files[items] with { Text = """{"name":"G.Items","references":["GUID:77"]}""" };
        Problems(ArchitectureCheck.Unity(Declaration(s_modules), files)).Should().Contain("which could be anything");
    }

    [Theory]
    [InlineData("GameRules", "Engine", "may not use the engine module 'Engine'")]
    [InlineData("GameRules", "GameSaves", "a part with the role rules may use only: contracts")]
    [InlineData("GameAuth", "GameRules", "a part with the role tooling may use only: contracts")]
    [InlineData("GameNew", "Core", "isn't declared")]
    public void AnUnrealModuleUsesOnlyWhatItMay(string name, string uses, string rule)
    {
        const string declaration = """
            { "rulesMayUseEngineModules": ["Core"], "modules": [
              { "name": "GameCore", "role": "contracts" },
              { "name": "GameRules", "role": "rules", "mayReference": ["GameCore", "GameSaves"] },
              { "name": "GameSaves", "role": "storage", "mayReference": ["GameCore"] },
              { "name": "GameAuth", "role": "tooling", "mayReference": ["GameRules"] },
              { "name": "Game", "role": "composition", "mayReference": ["GameCore", "GameRules", "GameSaves", "GameAuth"] },
              { "name": "GameTools", "role": "composition", "mayReference": ["Game"] } ] }
            """;
        Dictionary<string, string> modules = new()
        {
            ["GameCore"] = "\"Core\"", ["GameRules"] = "\"Core\", \"GameCore\"", ["GameSaves"] = "\"SQLiteCore\", \"GameCore\"", ["GameAuth"] = "\"Engine\"",
            ["Game"] = "\"Engine\", \"GameRules\"", ["GameTools"] = "\"Game\"",
        };
        Problems(ArchitectureCheck.Unreal(declaration, Builds())).Should().BeEmpty();
        modules[name] = "\"" + uses + "\"";
        Problems(ArchitectureCheck.Unreal(declaration, Builds())).Should().Contain(rule);
        Problems(ArchitectureCheck.Unreal(declaration.Replace("\"storage\"", "\"storige\"", StringComparison.Ordinal), Builds())).Should().Contain("unknown role 'storige'");

        CodeFile[] Builds() => [.. modules.Select(each => new CodeFile("Source/" + each.Key + "/" + each.Key + ".Build.cs", "AddRange(new string[] { " + each.Value + " });"))];
    }

    private static Part[] With(Part[] game, string from, string to) => [.. game.Select(each => each.Name == from ? Uses(each, to) : each)];

    private static Part Uses(Part part, string more) => part with { Uses = [.. part.Uses, more] };

    private static string Check(Part[] game, params CodeFile[] more) => Problems(ArchitectureCheck.Unity(Declaration(game), [.. Files(game), .. more]));

    private static string Problems(ArchitectureResult result) => string.Join('\n', result.Problems);

    private static string Full(string name) => name.StartsWith("Unity.", StringComparison.Ordinal) ? name : "G." + name;

    private static string Declaration(Part[] game) => JsonSerializer.Serialize(new
    {
        ours = "G.",
        displayPackages = new[] { "Unity.InputSystem" },
        assemblies = game.Select(each => new
        {
            name = Full(each.Name), role = each.Role, path = "Code/" + each.Name, of = Full(each.Of), display = each.Display, mayReference = (each.May ?? each.Uses).Select(Full),
        }),
    });

    private static CodeFile[] Files(Part[] game) =>
        [.. game.Select(each => new CodeFile("Code/" + each.Name + "/" + each.Name + ".asmdef", JsonSerializer.Serialize(new { name = Full(each.Name), references = each.Uses.Select(Full) })))];
}
