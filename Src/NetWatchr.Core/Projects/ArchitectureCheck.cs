using System.Text.Json;
using System.Text.RegularExpressions;

namespace NetWatchr.Core.Projects;

/// <summary>A file that says what one part of a game's code uses: an .asmdef, with its .meta, or a Build.cs.</summary>
public sealed record CodeFile(string Path, string Text, string? Meta = null);

/// <summary>How many parts the game declares, and everything that is wrong.</summary>
public sealed record ArchitectureResult(int Parts, IReadOnlyList<string> Problems);

/// <summary>
/// Compares a game's assemblies (Unity) or modules (Unreal) with the graph it declares in <c>architecture/modules.json</c>. Each part
/// has a role there and a list of what it may use. What a role may use is the same in every game and is decided here, so a longer list can't talk a
/// part around it. A game's rules either know each other only through Contracts (role "module"), or lie in layers that may use the ones
/// below ("rules", "gameplay"). It can't have both, so neither can be used to get out of the other.
/// </summary>
public static partial class ArchitectureCheck
{
    public const string FileName = "architecture/modules.json";

    private const string Contracts = "contracts";
    private const string Module = "module";
    private const string Rules = "rules";
    private const string Gameplay = "gameplay";
    private const string Kit = "presentation-kit";
    private const string Presentation = "presentation";
    private const string Tooling = "tooling";
    private const string Shared = "composition";
    private const string Server = "composition-server";
    private const string Client = "composition-client";
    private const string Editor = "editor";
    private const string Tests = "tests";

    /// <summary>What each role may use. The composition root, editors and tests have rules of their own.</summary>
    private static readonly Dictionary<string, string[]> MayUse = new(StringComparer.Ordinal)
    {
        [Contracts] = [],
        [Module] = [Contracts],
        [Rules] = [Contracts],
        [Gameplay] = [Contracts, Rules],
        ["storage"] = [Contracts],
        [Kit] = [Contracts],
        [Presentation] = [Contracts, Kit, Rules, Gameplay],
        [Tooling] = [Contracts],
    };

    private static readonly string[] Compositions = [Shared, Server, Client];
    private static readonly string[] Companions = [Editor, Tests];

    private sealed record Part(string Name, string Role, string Path, string Of, IReadOnlySet<string> MayReference, bool Display);

    private sealed record Found(string Name, string Path, IReadOnlyList<string> References);

    /// <summary>The assemblies that are only the server's and only the client's, as the game declares them. None when it isn't split, or can't be read.</summary>
    public static (IReadOnlyList<string> Server, IReadOnlyList<string> Client) Sides(string declaration)
    {
        List<string> problems = [];
        using JsonDocument? document = Parse(FileName, declaration, problems);
        if (document is null)
            return ([], []);
        Dictionary<string, Part> declared = Declared(document.RootElement, "assemblies", problems);
        return ([.. declared.Values.Where(each => each.Role == Server).Select(each => each.Name)], [.. declared.Values.Where(each => each.Role == Client).Select(each => each.Name)]);
    }

    /// <summary>Checks a Unity game: every assembly it has is declared, and uses only what it may.</summary>
    public static ArchitectureResult Unity(string declaration, IReadOnlyList<CodeFile> files)
    {
        List<string> problems = [];
        using JsonDocument? document = Parse(FileName, declaration, problems);
        if (document is null)
            return new ArchitectureResult(0, problems);
        JsonElement root = document.RootElement;
        string ours = Text(root, "ours");
        if (ours.Length == 0)
            return new ArchitectureResult(0, [FileName + ": 'ours' (what the names of the game's own assemblies start with) is missing."]);
        Dictionary<string, Part> declared = Declared(root, "assemblies", problems);
        string[] displayPackages = [.. Texts(root, "displayPackages")];

        Dictionary<string, Found> found = new(StringComparer.Ordinal);
        Dictionary<string, string> byGuid = new(StringComparer.OrdinalIgnoreCase);
        foreach (CodeFile file in files.OrderBy(each => each.Path, StringComparer.Ordinal))
        {
            bool theirs = ProjectPaths.IsThirdParty(file.Path) || file.Path.StartsWith("Packages/", StringComparison.Ordinal);
            if (file.Path.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase))
            {
                if (!theirs)
                    problems.Add(file.Path + ": .asmref files aren't allowed: they put code from one folder into another assembly. Declare a real assembly instead.");
                continue;
            }
            using JsonDocument? assembly = Parse(file.Path, file.Text, problems);
            if (assembly is null)
                continue;
            string name = Text(assembly.RootElement, "name");
            if (Guid().Match(file.Meta ?? "") is { Success: true } guid)
                byGuid[guid.Groups[1].Value] = name;
            bool named = name.StartsWith(ours, StringComparison.Ordinal);
            if (theirs && !named)
                continue;
            if (!named)
                problems.Add(file.Path + ": '" + name + "' doesn't start with '" + ours + "'. Anything that isn't the game's own belongs in a package or under ThirdParty/.");
            if (found.TryGetValue(name, out Found? other))
            {
                problems.Add(file.Path + ": the assembly name '" + name + "' is also used by " + other.Path + ".");
                continue;
            }
            found[name] = new Found(name, file.Path, [.. Texts(assembly.RootElement, "references")]);
            if (!named)
                continue;
            string folder = file.Path[..Math.Max(0, file.Path.LastIndexOf('/'))];
            if (!declared.TryGetValue(name, out Part? part))
                problems.Add(file.Path + ": '" + name + "' isn't declared in " + FileName + ". Declare its role and what it may reference.");
            else if (part.Path != folder)
                problems.Add(file.Path + ": '" + name + "' is declared at '" + part.Path + "' but is in '" + folder + "'.");
        }
        foreach (string name in declared.Keys.Where(each => !found.ContainsKey(each)))
            problems.Add(FileName + ": '" + name + "' is declared but no .asmdef has that name.");

        bool split = declared.Values.Any(each => each.Role is Server or Client);
        foreach (string role in split ? Compositions : [Shared])
            ExactlyOne(declared, role, problems);

        List<Found> resolved = [];
        foreach (Found each in found.Values.Where(each => declared.ContainsKey(each.Name)))
        {
            List<string> references = [];
            foreach (string reference in each.References)
            {
                if (!reference.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase))
                    references.Add(reference);
                else if (byGuid.TryGetValue(reference[5..], out string? name))
                    references.Add(name);
                else
                    problems.Add(each.Path + ": references '" + reference + "', which could be anything. Refer to it by name.");
            }
            resolved.Add(each with { References = references });
            if (RunsOnServer(declared[each.Name], split))
            {
                foreach (string reference in references.Where(name => displayPackages.Any(package => name == package || name.StartsWith(package + ".", StringComparison.Ordinal))))
                    problems.Add(each.Path + ": references '" + reference + "', but the server runs this, and that package needs a display ('displayPackages' in " + FileName
                        + "). Move the code to the client part, or mark a tool only clients use \"display\": true.");
            }
        }
        References(declared, resolved.Select(each => each with { References = [.. each.References.Where(name => name.StartsWith(ours, StringComparison.Ordinal))] }).ToList(), split, problems);
        return new ArchitectureResult(declared.Count, problems);
    }

    /// <summary>Checks an Unreal game: every module it has is declared, and uses only what it may, the engine's modules included.</summary>
    public static ArchitectureResult Unreal(string declaration, IReadOnlyList<CodeFile> files)
    {
        List<string> problems = [];
        using JsonDocument? document = Parse(FileName, declaration, problems);
        if (document is null)
            return new ArchitectureResult(0, problems);
        Dictionary<string, Part> declared = Declared(document.RootElement, "modules", problems);
        HashSet<string> engineForRules = Texts(document.RootElement, "rulesMayUseEngineModules").ToHashSet(StringComparer.Ordinal);

        Dictionary<string, Found> found = new(StringComparer.Ordinal);
        foreach (CodeFile file in files.OrderBy(each => each.Path, StringComparer.Ordinal))
        {
            string name = file.Path[(file.Path.LastIndexOf('/') + 1)..^".Build.cs".Length];
            if (!found.TryAdd(name, new Found(name, file.Path, [.. Quoted().Matches(file.Text).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal)])))
                problems.Add(file.Path + ": the module name '" + name + "' is also used by " + found[name].Path + ".");
            else if (!declared.TryGetValue(name, out Part? part))
                problems.Add(file.Path + ": '" + name + "' isn't declared in " + FileName + ". Declare its role and what it may reference.");
            else if (part.Role is Contracts or Rules)
            {
                foreach (string engine in found[name].References.Where(each => !declared.ContainsKey(each) && !engineForRules.Contains(each)))
                    problems.Add(file.Path + ": '" + name + "' (" + part.Role + ") may not use the engine module '" + engine + "' ('rulesMayUseEngineModules' in " + FileName + ").");
            }
        }
        foreach (string name in declared.Keys.Where(each => !found.ContainsKey(each)))
            problems.Add(FileName + ": '" + name + "' is declared but has no Build.cs.");
        if (!declared.Values.Any(each => each.Role == Shared))
            problems.Add(FileName + ": no module has the role '" + Shared + "'.");
        References(declared, found.Values.Where(each => declared.ContainsKey(each.Name))
            .Select(each => each with { References = [.. each.References.Where(declared.ContainsKey)] }).ToList(), split: false, problems);
        return new ArchitectureResult(declared.Count, problems);
    }

    private static Dictionary<string, Part> Declared(JsonElement root, string list, List<string> problems)
    {
        Dictionary<string, Part> declared = new(StringComparer.Ordinal);
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(list, out JsonElement parts) || parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() == 0)
        {
            problems.Add(FileName + ": '" + list + "' must list the game's own.");
            return declared;
        }
        foreach (JsonElement each in parts.EnumerateArray())
        {
            Part part = new(Text(each, "name"), Text(each, "role"), Text(each, "path"), Text(each, "of"), Texts(each, "mayReference").ToHashSet(StringComparer.Ordinal),
                each.ValueKind == JsonValueKind.Object && each.TryGetProperty("display", out JsonElement display) && display.ValueKind == JsonValueKind.True);
            if (!MayUse.ContainsKey(part.Role) && !Compositions.Contains(part.Role) && !Companions.Contains(part.Role))
                problems.Add(FileName + ": '" + part.Name + "' has the unknown role '" + part.Role + "' (known: " + string.Join(", ", MayUse.Keys.Concat(Compositions).Concat(Companions)) + ").");
            if (!declared.TryAdd(part.Name, part))
                problems.Add(FileName + ": '" + part.Name + "' is declared twice.");
        }
        foreach (Part part in declared.Values.Where(each => Companions.Contains(each.Role) && !declared.ContainsKey(each.Of)))
            problems.Add(FileName + ": '" + part.Name + "' (" + part.Role + ") must name the one it belongs to in 'of'.");
        if (declared.Values.Any(each => each.Role == Module) && declared.Values.Any(each => each.Role is Rules or Gameplay))
            problems.Add(FileName + ": a game has either modules (role 'module') or layers (roles 'rules' and 'gameplay'), not both.");
        ExactlyOne(declared, Contracts, problems);
        return declared;
    }

    private static void ExactlyOne(Dictionary<string, Part> declared, string role, List<string> problems)
    {
        int count = declared.Values.Count(each => each.Role == role);
        if (count != 1)
            problems.Add(FileName + ": exactly one must have the role '" + role + "' (found " + count + ").");
    }

    private static bool RunsOnServer(Part part, bool split) => part.Role switch
    {
        Contracts or Module or Rules or Gameplay or "storage" or Server => true,
        Shared => split,
        Tooling => !part.Display,
        _ => false,
    };

    private static void References(Dictionary<string, Part> declared, IReadOnlyList<Found> found, bool split, List<string> problems)
    {
        foreach (Found from in found)
        {
            Part part = declared[from.Name];
            foreach (string name in from.References)
            {
                if (!part.MayReference.Contains(name))
                    problems.Add(from.Path + ": '" + from.Name + "' references '" + name + "', which its mayReference list in " + FileName + " doesn't allow.");
                if (declared.TryGetValue(name, out Part? target) && Broken(declared, part, target, split) is { } rule)
                    problems.Add(from.Path + ": '" + from.Name + "' (" + part.Role + ") references '" + name + "' (" + target.Role + "), but " + rule + ".");
            }
        }
        Cycles(found.ToDictionary(each => each.Name, each => each.References, StringComparer.Ordinal), problems);
    }

    /// <summary>The rule that one part using another breaks, or null.</summary>
    private static string? Broken(Dictionary<string, Part> declared, Part part, Part target, bool split)
    {
        if (Companions.Contains(part.Role))
        {
            return declared.TryGetValue(part.Of, out Part? owner) && !OwnersMay(declared, owner, target, split)
                ? "it may use only '" + part.Of + "', what that may use, Contracts, tooling and the presentation kit"
                : null;
        }
        if (!Compositions.Contains(part.Role))
        {
            return !MayUse.TryGetValue(part.Role, out string[]? may) || may.Contains(target.Role) ? null
                : may.Length == 0 ? part.Role + " uses nothing of the game's own" : "a part with the role " + part.Role + " may use only: " + string.Join(", ", may);
        }
        if (Companions.Contains(target.Role))
            return "the composition root doesn't use editors or tests";
        if (!split)
            return null;
        if (part.Role == Client)
            return target.Role is Server or Client ? "the client part reaches the server over the network, or through the shared part" : null;
        if (Compositions.Contains(target.Role))
            return part.Role == Server && target.Role == Shared ? null : "the server runs this, and only its server part may use another part, the shared one";
        return target.Role is Presentation or Kit || target.Display
            ? "the server runs this, and '" + target.Name + "' has a display: what draws, plays sound or reads input belongs in the client part"
            : null;
    }

    private static bool OwnersMay(Dictionary<string, Part> declared, Part owner, Part target, bool split)
    {
        if (target.Name == owner.Name || target.Role is Contracts or Tooling or Kit)
            return true;
        if (!Compositions.Contains(owner.Role))
            return owner.MayReference.Contains(target.Name) && Broken(declared, owner, target, split) is null;
        return !Companions.Contains(target.Role)
            && (split && Compositions.Contains(target.Role) || declared.Values.Any(each => Compositions.Contains(each.Role) && each.MayReference.Contains(target.Name)));
    }

    private static void Cycles(Dictionary<string, IReadOnlyList<string>> edges, List<string> problems)
    {
        HashSet<string> done = new(StringComparer.Ordinal);
        List<string> path = [];
        foreach (string name in edges.Keys.Order(StringComparer.Ordinal))
            Visit(name);

        void Visit(string name)
        {
            if (done.Contains(name) || !edges.TryGetValue(name, out IReadOnlyList<string>? uses))
                return;
            int start = path.IndexOf(name);
            if (start >= 0)
            {
                problems.Add("Cycle: " + string.Join(" -> ", path.Skip(start).Append(name)));
                return;
            }
            path.Add(name);
            foreach (string next in uses)
                Visit(next);
            path.RemoveAt(path.Count - 1);
            done.Add(name);
        }
    }

    private static JsonDocument? Parse(string path, string json, List<string> problems)
    {
        try
        {
            return JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            problems.Add(path + " isn't JSON: " + exception.Message);
            return null;
        }
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static IEnumerable<string> Texts(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(each => each.ValueKind == JsonValueKind.String).Select(each => each.GetString()!)
            : [];

    [GeneratedRegex(@"^guid:\s*([0-9a-fA-F]+)", RegexOptions.Multiline)]
    private static partial Regex Guid();

    /// <summary>Every quoted name in a Build.cs is something it uses. Anything cleverer than a plain list isn't allowed there.</summary>
    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex Quoted();
}
