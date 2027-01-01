using NetWatchr.Core.Games;

namespace NetWatchr.Core.Presentation;

/// <summary>What the Settings page says under a folder: what was found in it, or why nothing was.</summary>
public static class FolderNote
{
    public static string Games(string? folder, bool exists, int found) =>
        folder is null ? "Choose the folder your games are in, each in a folder of its own."
        : !exists ? "This folder doesn't exist. Choose another."
        : found == 0 ? "No games here. A game is a folder with a Unity, Unreal or Godot project and a " + GameManifest.FileName + "."
        : found == 1 ? "1 game here."
        : found.ToString(System.Globalization.CultureInfo.InvariantCulture) + " games here.";

    public static string Apps(string? folder, bool exists, int found) =>
        folder is null ? "Choose the folder your apps are in. NetWatchr can't list or build apps yet; it looks here for games too."
        : !exists ? "This folder doesn't exist. Choose another."
        : found == 0 ? "NetWatchr can't list or build apps yet. It looks here for games too, and found none."
        : Games(folder, exists, found);
}
