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
        ui.Named<Border>("Notice").IsVisible.Should().BeFalse("all is well");
        ui.Named<TextBlock>("EmptyTitle").Text.Should().Be("No game sessions yet");
    });

    /// <summary><b>What breaks if this fails:</b> Matt's settings are suddenly the defaults, and nothing says why.</summary>
    [Fact]
    public Task ADamagedSettingsFileIsSaidUntilClosed() => TestApp.Run(() =>
    {
        string kept = Path.Combine("data", "settings.json.unreadable-20270101-160905Z");
        using UiHarness ui = UiHarness.Start(saved: new MemorySettings { Problem = new Core.Settings.SettingsProblem(kept) });
        string? opened = null;
        ui.ViewModel.OpenFolder = folder => opened = folder;
        ui.Named<Border>("Notice").IsVisible.Should().BeTrue();
        ui.Named<TextBlock>("NoticeText").Text.Should().Contain("damaged").And.Contain("settings.json.unreadable-20270101-160905Z");
        ui.LogText.Should().Contain("Settings: the settings file can't be read");

        ui.Click(ui.Named<Button>("ShowKeptSettingsButton"));
        opened.Should().Be("data");
        ui.Click(ui.Named<Button>("CloseNoticeButton"));
        ui.Named<Border>("Notice").IsVisible.Should().BeFalse();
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
