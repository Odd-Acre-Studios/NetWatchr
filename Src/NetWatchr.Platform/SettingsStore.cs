using System.Text;
using NetWatchr.Core.Settings;

namespace NetWatchr.Platform;

/// <summary>
/// <c>settings.json</c> in the app's data folder (<see cref="AppPaths.Settings"/>): read once at start, written
/// whole and atomically (a crash mid-write leaves the old file, never half of one).
/// </summary>
public sealed class SettingsStore(string path) : ISettingsStore
{
    public string Path { get; } = path;

    public AppSettings Load()
    {
        try
        {
            return File.Exists(Path) ? AppSettings.FromJson(File.ReadAllText(Path)) : AppSettings.Default;
        }
        catch (IOException)
        {
            return AppSettings.Default;
        }
        catch (UnauthorizedAccessException)
        {
            return AppSettings.Default;
        }
    }

    /// <summary>Writes the settings; false if the disk refused (the app runs on with what it has).</summary>
    public bool Save(AppSettings settings)
    {
        string temporary = Path + "." + Environment.ProcessId + ".tmp";
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(temporary, settings.ToJson() + "\n", new UTF8Encoding(false));
            File.Move(temporary, Path, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temporary);
            }
            catch (IOException)
            {
            }
            return false;
        }
    }
}
