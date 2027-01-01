using System.Globalization;
using System.Text;
using NetWatchr.Core.Settings;

namespace NetWatchr.Platform;

/// <summary>
/// <c>settings.json</c> in the app's data folder (<see cref="AppPaths.Settings"/>): read once at start, written
/// whole and atomically (a crash mid-write leaves the old file, never half of one). A file that can't be read is moved
/// beside the new one, never overwritten.
/// </summary>
public sealed class SettingsStore(string path, TimeProvider? time = null) : ISettingsStore
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string Path { get; } = path;

    public SettingsProblem? Problem { get; private set; }

    public AppSettings Load()
    {
        if (!File.Exists(Path))
            return AppSettings.Default;
        if (Read() is { } settings)
            return settings;
        Problem = new SettingsProblem(SetAside());
        return AppSettings.Default;
    }

    /// <summary>The file's settings, or null when it's damaged or stays closed to us (a virus scanner lets go in a moment).</summary>
    private AppSettings? Read()
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return AppSettings.FromJson(File.ReadAllText(Path));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == ReadAttempts)
                    return null;
                Thread.Sleep(50);
            }
        }
    }

    private const int ReadAttempts = 5;

    /// <summary>Moves the unreadable file beside the new one; its new path, or null when it can't be moved.</summary>
    private string? SetAside()
    {
        string kept = Path + ".unreadable-" + _time.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "Z";
        try
        {
            File.Move(Path, kept);
            return kept;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the settings; false if the disk refused, or if that would overwrite a file that couldn't be read or moved (the
    /// app runs on with what it has).
    /// </summary>
    public bool Save(AppSettings settings)
    {
        if (Problem is { KeptAs: null })
            return false;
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
