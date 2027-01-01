using NetWatchr.Core.Settings;

namespace NetWatchr.Core.Presentation;

/// <summary>What the window says when the settings file couldn't be read.</summary>
public static class SettingsNotice
{
    public static string Text(SettingsProblem problem) => problem.KeptAs is { } kept
        ? "Your settings file was damaged, so NetWatchr started with its default settings. The damaged file is kept as " + Path.GetFileName(kept) + "."
        : "Your settings file can't be opened, so NetWatchr started with its default settings. Nothing you change is saved until you start it again and the file opens.";
}
