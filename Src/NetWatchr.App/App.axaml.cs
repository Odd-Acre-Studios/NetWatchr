using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using NetWatchr.App.Services;
using NetWatchr.App.ViewModels;
using NetWatchr.App.Views;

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
            var window = new MainWindow { DataContext = new MainWindowViewModel(host) };
            desktop.MainWindow = window;

            // A second launch asks this one to show its window.
            var activation = new CancellationTokenSource();
            _ = Program.Instance?.ListenAsync(() => Dispatcher.UIThread.Post(() => Show(window)), activation.Token);

            desktop.Exit += (_, _) =>
            {
                activation.Cancel();
                host.Dispose();
            };
            window.Opened += (_, _) => host.Start();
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
