using Avalonia.Controls;
using NetWatchr.App.Services;
using NetWatchr.Core.Updates;

namespace NetWatchr.App.Tests;

public sealed class MainWindowUiTests
{
    [Fact]
    public Task TheTitleCarriesTheVersion() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.Window.Title.Should().Be("NetWatchr v" + AppHost.Version);
        ui.Named<TextBlock>("EmptyTitle").Text.Should().Be("No game sessions yet");
    });

    [Fact]
    public Task ADevCopyShowsNoBannerAndSaysUpdatesAreOff() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start(installed: false);
        ui.Host.Updates.State.Status.Should().Be(UpdateStatus.Disabled);
        ui.Named<Border>("UpdateBanner").IsVisible.Should().BeFalse();
        ui.Named<TextBlock>("UpdateStatusText").Text.Should().StartWith("Updates are off in dev copies");
        ui.Named<Button>("CheckForUpdatesButton").IsEnabled.Should().BeFalse();
        ui.LogText.Should().Contain("Updates: not an installed copy; updates are off");
    });

    [Fact]
    public Task AnInstalledCopyFindsAnUpdateAndOffersRestartAndInstall() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start(installed: true);
        ui.Updater.Offered = "0.2.0";
        ui.Time.Advance(UpdateService.FirstCheckDelay);
        ui.Settle();

        ui.Named<Border>("UpdateBanner").IsVisible.Should().BeTrue();
        ui.Named<Border>("UpdateBanner").Classes.Should().Contain("ready");
        ui.Named<TextBlock>("UpdateBannerText").Text.Should().Be("Update v0.2.0 ready to install.");
        Button install = ui.Named<Button>("InstallUpdateButton");
        install.IsVisible.Should().BeTrue();

        install.Command!.Execute(null);
        ui.Updater.Applied.Should().Equal("restart");
    });

    [Fact]
    public Task QuittingWithADownloadedUpdateInstallsItOnExit() => TestApp.Run(() =>
    {
        UiHarness ui = UiHarness.Start(installed: true);
        ui.Updater.Offered = "0.2.0";
        ui.Time.Advance(UpdateService.FirstCheckDelay);
        ui.Settle();
        ui.Dispose();
        ui.Updater.Applied.Should().Equal("on exit");
    });
}
