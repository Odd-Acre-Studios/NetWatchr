using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetWatchr.App.Services;
using NetWatchr.Core.Presentation;
using NetWatchr.Core.Updates;

namespace NetWatchr.App.ViewModels;

/// <summary>
/// The main window. Thin by rule: what the banner and the update line say comes from Core
/// (<see cref="UpdateBanner"/>, <see cref="UpdateStatusText"/>), so it is tested without a window.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly AppHost _host;

    public MainWindowViewModel(AppHost host)
    {
        _host = host;
        host.Updates.StateChanged += Show;
        Show(host.Updates.State);
    }

    public string Title { get; } = "NetWatchr v" + AppHost.Version;

    [ObservableProperty]
    public partial UpdateBanner? Banner { get; private set; }

    [ObservableProperty]
    public partial UpdateStatusText UpdateText { get; private set; } = UpdateStatusText.From(new UpdateState(UpdateStatus.Idle));

    [RelayCommand]
    private Task CheckForUpdates() => _host.Updates.CheckAsync();

    [RelayCommand]
    private void InstallUpdate() => _host.Updates.Install();

    private void Show(UpdateState state)
    {
        Banner = UpdateBanner.From(state);
        UpdateText = UpdateStatusText.From(state);
    }
}
