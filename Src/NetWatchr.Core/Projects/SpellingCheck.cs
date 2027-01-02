using System.Reflection;
using System.Text.RegularExpressions;

namespace NetWatchr.Core.Projects;

/// <summary>A British spelling in a file, and the US one.</summary>
public sealed record Misspelling(string Path, int Line, string Found, string Right);

/// <summary>
/// Finds British spellings in a project's text files: whole words of Odd Acre's list, whatever their case. NetWatchr carries the list
/// (<c>conventions/us-english-words.txt</c>), so every project is held to the same words.
/// </summary>
public sealed class SpellingCheck
{
    private const string ListPath = "conventions/us-english-words.txt";

    private static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".txt", ".json", ".yml", ".yaml", ".toml", ".ini", ".xml", ".html",
        ".cs", ".cpp", ".h", ".hpp", ".c", ".inl", ".py", ".ps1", ".sh", ".bat", ".js", ".ts", ".css",
        ".csproj", ".props", ".targets", ".slnx", ".axaml",
        ".asmdef", ".asmref", ".uxml", ".uss", ".tss", ".shader", ".hlsl", ".cginc",
        ".uproject", ".uplugin", ".usf", ".ush", ".gd", ".godot", ".gdshader",
    };

    /// <summary>The list names the words, and CLAUDE.md may quote them as the rule. Nothing else belongs here.</summary>
    private static readonly HashSet<string> Exempt = new(StringComparer.Ordinal) { ListPath, "CLAUDE.md" };

    /// <summary>Names a third party owns, skipped only exactly as written here. Only for a name there is no way around.</summary>
    private static readonly string[] ThirdPartyNames = ["cancelled()"]; // GitHub Actions' status function.

    private readonly IReadOnlyDictionary<string, string> _words;
    private readonly Regex _wrong;

    public SpellingCheck(IReadOnlyDictionary<string, string> words)
    {
        _words = words;
        _wrong = new Regex(@"\b(" + string.Join('|', words.Keys.Select(Regex.Escape)) + @")\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }

    /// <summary>The check with the list that NetWatchr carries.</summary>
    public static SpellingCheck Ours { get; } = new(OurWords());

    public int Words => _words.Count;

    /// <summary>A list of "wrong right" pairs, one a line. Blank lines and lines that start with # are left out.</summary>
    public static IReadOnlyDictionary<string, string> Parse(string list)
    {
        Dictionary<string, string> words = new(StringComparer.OrdinalIgnoreCase);
        int number = 0;
        foreach (string line in list.Split('\n'))
        {
            number++;
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts[0].StartsWith('#'))
                continue;
            if (parts.Length != 2)
                throw new FormatException(ListPath + ":" + number + ": expected 'wrong right', got '" + line.Trim() + "'");
            if (!words.TryAdd(parts[0], parts[1]))
                throw new FormatException(ListPath + ":" + number + ": '" + parts[0] + "' is listed twice");
        }
        return words;
    }

    /// <summary>Whether a file is one this check reads, by its path from the project's folder.</summary>
    public static bool Reads(string path) =>
        Kinds.Contains(Path.GetExtension(path)) && !Exempt.Contains(path) && !ProjectPaths.IsThirdParty(path) && Path.GetFileName(path) != "packages-lock.json";

    public IEnumerable<Misspelling> Find(string path, IEnumerable<string> lines)
    {
        int number = 0;
        foreach (string line in lines)
        {
            number++;
            foreach (Match match in _wrong.Matches(line))
            {
                if (!ThirdPartyNames.Any(name => line.AsSpan(match.Index).StartsWith(name, StringComparison.Ordinal)))
                    yield return new Misspelling(path, number, match.Value, _words[match.Value]);
            }
        }
    }

    private static IReadOnlyDictionary<string, string> OurWords()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("us-english-words.txt")!;
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }
}
