using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// The Unity kit's files, which this program carries, and the copy of them in a game. A game's copy is exactly the same or wrong:
/// what a game needs different is changed in NetWatchr, for every game.
/// </summary>
public static class KitFiles
{
    private const string Prefix = "kit/unity/";
    private const string Package = "package.json";

    /// <summary>What was installed, for the next install to tell the kit's old files from somebody's own. Unity skips names with a dot.</summary>
    private const string Installed = ".installed";

    /// <summary>The kit's files by their place in its folder. Line ends are plain, whatever git made of them.</summary>
    private static readonly Lazy<SortedDictionary<string, byte[]>> Ours = new(() =>
    {
        Assembly here = typeof(KitFiles).Assembly;
        SortedDictionary<string, byte[]> files = new(StringComparer.Ordinal);
        foreach (string name in here.GetManifestResourceNames().Where(each => each.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            using Stream stream = here.GetManifestResourceStream(name)!;
            using MemoryStream bytes = new();
            stream.CopyTo(bytes);
            files[name[Prefix.Length..].Replace('\\', '/')] = Plain(bytes.ToArray());
        }
        return files;
    });

    public static string Version => VersionOf(Encoding.UTF8.GetString(Ours.Value[Package]));

    public static IReadOnlyCollection<string> Names => Ours.Value.Keys;

    public static bool IsIn(string game) => File.Exists(Path.Combine(FolderIn(game), Package));

    public static string FolderIn(string game) => Path.Combine([game, .. GameProject.KitFolder.Split('/')]);

    /// <summary>What is wrong with the kit in a game: nothing when it is this NetWatchr's, unchanged.</summary>
    public static IReadOnlyList<string> Problems(string game)
    {
        string folder = FolderIn(game);
        if (!IsIn(game))
            return ["The kit isn't in this game. Put it in with netwatchr-cli kit install."];
        string version = VersionOf(File.ReadAllText(Path.Combine(folder, Package)));
        if (version != Version)
            return ["The kit in this game is " + version + ", and this NetWatchr has " + Version + ". Put it in with netwatchr-cli kit install."];
        return Ours.Value.Where(each => !IsSame(folder, each.Key, each.Value)).Select(each => each.Key + (File.Exists(Path.Combine(folder, each.Key)) ? " was changed." : " is missing."))
            .Concat(Others(folder).Select(each => each + " isn't the kit's.")).ToList();
    }

    /// <summary>Puts the kit in a game, over an older one. Returns why it couldn't, with nothing changed, or null.</summary>
    public static string? Install(string game)
    {
        string folder = FolderIn(game);
        HashSet<string> before = File.Exists(Path.Combine(folder, Installed)) ? File.ReadAllLines(Path.Combine(folder, Installed)).ToHashSet(StringComparer.Ordinal) : [];
        List<string> others = Others(folder).ToList();
        if (others.Where(each => !before.Contains(each)).ToList() is { Count: > 0 } foreign)
            return GameProject.KitFolder + " has files that aren't the kit's: " + string.Join(", ", foreign) + ". Move them out first.";
        foreach (string old in others)
            File.Delete(Path.Combine(folder, old));
        foreach ((string name, byte[] bytes) in Ours.Value)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        File.WriteAllText(Path.Combine(folder, Installed), string.Join('\n', Ours.Value.Keys) + "\n");
        return null;
    }

    /// <summary>Writes the kit's own code to a folder, for a release that doesn't have it, and returns the files.</summary>
    internal static List<string> WriteSources(string folder)
    {
        Directory.CreateDirectory(folder);
        List<string> files = [];
        foreach ((string name, byte[] bytes) in Ours.Value.Where(each => each.Key.StartsWith("Runtime/", StringComparison.Ordinal) && each.Key.EndsWith(".cs", StringComparison.Ordinal)))
        {
            files.Add(Path.Combine(folder, Path.GetFileName(name)));
            File.WriteAllBytes(files[^1], bytes);
        }
        return files;
    }

    private static IEnumerable<string> Others(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(each => Path.GetRelativePath(folder, each).Replace('\\', '/'))
                .Where(each => each != Installed && !Ours.Value.ContainsKey(each)).Order(StringComparer.Ordinal).ToList()
            : [];

    private static bool IsSame(string folder, string name, byte[] bytes)
    {
        string path = Path.Combine(folder, name);
        return File.Exists(path) && SHA256.HashData(Plain(File.ReadAllBytes(path))).AsSpan().SequenceEqual(SHA256.HashData(bytes));
    }

    private static byte[] Plain(byte[] text) => text.Where(each => each != (byte)'\r').ToArray();

    private static string VersionOf(string package)
    {
        using JsonDocument document = JsonDocument.Parse(package);
        return document.RootElement.GetProperty("version").GetString() ?? "?";
    }
}
