using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using NetWatchr.App.ViewModels;

namespace NetWatchr.App.Tests;

/// <summary>
/// Renders the real window, with a realistic session and games list, to PNGs for a design review. Runs only when
/// NETWATCHR_SHOTS names a folder; otherwise it passes without drawing (it checks nothing a person wouldn't look at).
/// </summary>
public sealed class ScreenshotTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public Task TheMainScreens() => TestApp.Run(() =>
    {
        string? folder = Environment.GetEnvironmentVariable("NETWATCHR_SHOTS");
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }
        Directory.CreateDirectory(folder);
        string[] games = new[] { "Firefly Row", "Example Game", "Character Game" }.Select(MakeGame).ToArray();

        using (UiHarness empty = UiHarness.Start())
        {
            empty.Run(TimeSpan.FromSeconds(1));
            Shoot(empty, folder, "1-sessions-empty");
        }

        using UiHarness ui = UiHarness.Start(saved: new MemorySettings { Stored = new Core.Settings.AppSettings { GameFolders = games, HiddenGames = [games[1]] } });
        ui.Games.Start(1, "server", "server", "Firefly Row");
        ui.Games.Start(2, "client", "client1", "Firefly Row");
        ui.Games.Start(3, "client", "client2", "Firefly Row");
        const string sample = """{"type":"sample","t":12,"fps":143.6,"worstFrameMs":9,"gauges":{"players":2,"nodes":261},"connections":[{"id":1,"rttMs":56.3}]}""";
        ui.Games.Send(1, """{"type":"sample","t":12,"fps":59.8,"worstFrameMs":21,"gauges":{"players":2,"nodes":261},"connections":[{"id":1,"rttMs":48.1},{"id":2,"rttMs":61.4}]}""");
        ui.Games.Send(2, sample);
        ui.Games.Send(3, sample);
        for (int i = 0; i < 12; i++)
        {
            string name = i % 3 == 0 ? "node.gathered" : i % 3 == 1 ? "player.idle" : "move.jumped";
            ui.Games.Send(2, "{\"type\":\"event\",\"t\":" + (13 + i) + ",\"name\":\"" + name + "\",\"fields\":{\"node\":" + i + "}}");
        }
        ui.Games.Send(2, """{"type":"problem","t":30,"kind":"warning","text":"Server Tick Batching has occurred due to the server falling behind its desired SimulationTickRate."}""");
        ui.Run(TimeSpan.FromSeconds(2));
        SessionsViewModel sessions = ui.ViewModel.Sessions;
        ListBox list = ui.Named<ListBox>("ProcessList");
        ui.Click(list.ContainerFromIndex(sessions.Rows.IndexOf(sessions.Processes.First(p => p.Name == "client1")))!);
        Shoot(ui, folder, "2-sessions-live");

        ui.Named<TabControl>("DetailTabs").SelectedIndex = 1;
        ui.Settle();
        Shoot(ui, folder, "3-sessions-commands");

        ui.Named<TabControl>("Tabs").SelectedIndex = 1;
        ui.Settle();
        Shoot(ui, folder, "4-games");
        ui.Choose(ui.Named<ComboBox>("GameFilterChoice"), NetWatchr.Core.Presentation.GameFilter.All);
        ui.RightClick(ui.Named<ListBox>("GameList").ContainerFromIndex(1)!);
        Shoot(ui, folder, "4-games-all-menu");

        ui.Click(ui.Named<TabItem>("SettingsTab"));
        Shoot(ui, folder, "5-settings");

        using UiHarness first = UiHarness.Start(saved: new MemorySettings { Problem = new Core.Settings.SettingsProblem("settings.json.unreadable-20270101-160905Z") });
        first.Click(first.Named<TabItem>("GamesTab"));
        Shoot(first, folder, "6-games-none-and-notice");
        first.Click(first.Named<TabItem>("SettingsTab"));
        first.Window.Width = first.Window.MinWidth;
        first.Window.Height = first.Window.MinHeight;
        Shoot(first, folder, "7-settings-none-smallest");
    });

    private string MakeGame(string product)
    {
        string folder = Path.Combine(_root, product.Replace(" ", string.Empty));
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        Directory.CreateDirectory(Path.Combine(folder, "Packages"));
        Directory.CreateDirectory(Path.Combine(folder, "Build", "Win64"));
        File.WriteAllText(Path.Combine(folder, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.7.0f1\n");
        File.WriteAllText(Path.Combine(folder, "ProjectSettings", "ProjectSettings.asset"),
            "PlayerSettings:\n  companyName: Odd Acre Studios\n  productName: " + product + "\n  bundleVersion: 0.0.1\n");
        File.WriteAllText(Path.Combine(folder, "netwatchr.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "Packages", "manifest.json"), """{"dependencies":{"com.unity.netcode":"7.2.0"}}""");
        File.WriteAllText(Path.Combine(folder, "Build", "Win64", product + ".exe"), "");
        return folder;
    }

    private static void Shoot(UiHarness ui, string folder, string name)
    {
        ui.Settle(300);
        using WriteableBitmap? frame = ui.Window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
