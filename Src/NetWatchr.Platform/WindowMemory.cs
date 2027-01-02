using System.Runtime.Versioning;
using Microsoft.Win32;

namespace NetWatchr.Platform;

/// <summary>
/// The window size, place and mode that Unity remembers for a game. A driven run writes its own there, and the game a person plays
/// reads them, so they are put back when the run is over. Nothing else of the game's is touched.
/// </summary>
/// <remarks>Two runs of one game at once can still leave the first one's behind, and so does a NetWatchr that is killed.</remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowMemory : IDisposable
{
    private const string Prefix = "Screenmanager ";

    private readonly string _key;
    private readonly Dictionary<string, (object Value, RegistryValueKind Kind)> _before;

    private WindowMemory(string key)
    {
        _key = key;
        _before = Read(key);
    }

    public static WindowMemory Keep(string company, string product) => new(@"Software\" + company + @"\" + product);

    public void Dispose()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_key, writable: true);
        if (key is null)
            return;
        foreach (string name in Read(_key).Keys.Where(name => !_before.ContainsKey(name)))
            key.DeleteValue(name, throwOnMissingValue: false);
        foreach ((string name, (object value, RegistryValueKind kind)) in _before)
            key.SetValue(name, value, kind);
    }

    private static Dictionary<string, (object, RegistryValueKind)> Read(string path)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(path);
        return key is null ? [] : key.GetValueNames().Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
            .ToDictionary(name => name, name => (key.GetValue(name)!, key.GetValueKind(name)), StringComparer.Ordinal);
    }
}
