using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using NetWatchr.App.Services;
using NetWatchr.App.ViewModels;
using NetWatchr.App.Views;
using NetWatchr.Platform;

namespace NetWatchr.App;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

            AppHost host = AppHost.CreateReal(dev: Program.IsDevCopy);
            var viewModel = new MainWindowViewModel(host) { OpenFolder = ShellOpen.Folder };
            viewModel.Sessions.Open = ShellOpen.Path;
            var window = new MainWindow { DataContext = viewModel, Host = host };
            desktop.MainWindow = window;

            // Reads the game processes about ten times a second, on the UI thread (the monitor's one thread).
            var pump = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => viewModel.Tick());

            // A second launch asks this one to show its window.
            var activation = new CancellationTokenSource();
            _ = Program.Instance?.ListenAsync(() => Dispatcher.UIThread.Post(() => Show(window)), activation.Token);

            desktop.Exit += (_, _) =>
            {
                pump.Stop();
                activation.Cancel();
                host.Dispose();
            };
            window.Opened += (_, _) =>
            {
                host.Start();
                pump.Start();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static void Show(Window window)
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }
}
