namespace NetWatchr.Platform;

/// <summary>
/// Watches the folder where a game saves for the person who plays it. A release can't tell NetWatchr where it saves, so a game that doesn't mind
/// <c>-saveFolder</c> is found out by what changes here. What was there before is kept beside the run, until it is sure that nothing changed.
/// </summary>
public sealed class PlayersSaves : IDisposable
{
    private readonly string _folder;
    private readonly string _kept;
    private readonly Dictionary<string, (long, DateTime)> _before;

    /// <param name="folder">Where the game saves for a player.</param>
    /// <param name="kept">Where a copy of it goes meanwhile.</param>
    public PlayersSaves(string folder, string kept)
    {
        _folder = folder;
        _kept = kept;
        _before = Look();
        foreach (string name in _before.Keys)
        {
            string to = Path.Combine(kept, name);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(folder, name), to);
        }
    }

    /// <summary>Where Unity keeps a game's files for whoever uses this computer.</summary>
    public static string FolderOf(string company, string product) =>
        Path.Combine(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))!, "LocalLow", company, product);

    /// <summary>What to say when somebody's own files changed, or null.</summary>
    public string? Problem()
    {
        Dictionary<string, (long, DateTime)> now = Look();
        string? changed = now.Where(each => !_before.TryGetValue(each.Key, out (long, DateTime) old) || old != each.Value).Select(each => each.Key)
            .Concat(_before.Keys.Where(each => !now.ContainsKey(each))).Order(StringComparer.Ordinal).FirstOrDefault();
        return changed is null ? null
            : changed + " changed in " + _folder + ", where this game saves for a player. Either somebody is playing it now, or the release doesn't mind -saveFolder. "
                + "What was there before is in " + _kept + ".";
    }

    public void Dispose()
    {
        if (Problem() is null && Directory.Exists(_kept))
            Directory.Delete(_kept, recursive: true);
    }

    /// <summary>Every file but Unity's own: its log, and what its services remember.</summary>
    private Dictionary<string, (long, DateTime)> Look()
    {
        if (!Directory.Exists(_folder))
            return [];
        return new DirectoryInfo(_folder).EnumerateFiles("*", SearchOption.AllDirectories).Select(each => (File: each, Name: Path.GetRelativePath(_folder, each.FullName)))
            .Where(each => each.Name is not ("Player.log" or "Player-prev.log") && !each.Name.StartsWith("Unity" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToDictionary(each => each.Name, each => (each.File.Length, each.File.LastWriteTimeUtc), StringComparer.OrdinalIgnoreCase);
    }
}
