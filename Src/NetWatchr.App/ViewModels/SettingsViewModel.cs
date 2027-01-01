using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetWatchr.App.Services;
using NetWatchr.Core.Presentation;
using NetWatchr.Core.Settings;
using NetWatchr.Platform;

namespace NetWatchr.App.ViewModels;

/// <summary>The Settings page: the one folder with games and the one with apps. A change applies and saves at once.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly GamesViewModel _games;

    public SettingsViewModel(AppHost host, GamesViewModel games)
    {
        _host = host;
        _games = games;
        games.Refreshed += Show;
        Show();
    }

    /// <summary>Asks for a folder, given the dialog's title and where to start (the window's folder picker; tests set their own).</summary>
    public Func<string, string?, Task<string?>>? PickFolder { get; set; }

    [ObservableProperty]
    public partial string GamesFolder { get; private set; } = "";

    [ObservableProperty]
    public partial string GamesNote { get; private set; } = "";

    [ObservableProperty]
    public partial string AppsFolder { get; private set; } = "";

    [ObservableProperty]
    public partial string AppsNote { get; private set; } = "";

    [RelayCommand]
    private Task ChooseGamesFolder() => Choose("Choose the folder your games are in", _host.Settings.GamesFolder, (settings, folder) => settings with { GamesFolder = folder });

    [RelayCommand]
    private Task ChooseAppsFolder() => Choose("Choose the folder your apps are in", _host.Settings.AppsFolder, (settings, folder) => settings with { AppsFolder = folder });

    private async Task Choose(string title, string? current, Func<AppSettings, string, AppSettings> change)
    {
        if (PickFolder is null || await PickFolder(title, current) is not { Length: > 0 } folder)
            return;
        _host.Log.UserAction(title + ": " + folder);
        _host.UpdateSettings(settings => change(settings, folder));
        _games.LeaveFolder(current);
        _games.Refresh();
    }

    private void Show()
    {
        (GamesFolder, GamesNote) = Describe(_host.Settings.GamesFolder, FolderNote.Games);
        (AppsFolder, AppsNote) = Describe(_host.Settings.AppsFolder, FolderNote.Apps);
    }

    private static (string Folder, string Note) Describe(string? folder, Func<string?, bool, int, string> note) =>
        (folder ?? "Not chosen", note(folder, Directory.Exists(folder), folder is null ? 0 : GameDiscovery.Find([folder]).Count));
}
