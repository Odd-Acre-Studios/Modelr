using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Modelr.App.Services;
using Modelr.App.ViewModels;
using Modelr.App.Views;

namespace Modelr.App;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            AppHost host = AppHost.CreateReal(action => Dispatcher.UIThread.Post(action), Program.IsDevCopy);
            // Logged before the app closes, so a crash leaves its reason behind.
            Dispatcher.UIThread.UnhandledException += (_, e) => host.Log.Crashed("UI thread", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception error)
                    host.Log.Crashed("app", error);
            };
            TaskScheduler.UnobservedTaskException += (_, e) => host.Log.Crashed("background task", e.Exception);

            var window = new MainWindow(host) { DataContext = new MainWindowViewModel(host) };
            desktop.MainWindow = window;
            var listening = new CancellationTokenSource();
            _ = Program.Instance?.ListenAsync(() => Dispatcher.UIThread.Post(() => Show(window)), listening.Token);
            window.Opened += (_, _) => host.Start();
            desktop.Exit += (_, _) =>
            {
                listening.Cancel();
                // Off this thread, which is busy waiting here. Ending ssh takes a moment at most.
                Task.Run(async () => await host.DisposeAsync()).Wait(TimeSpan.FromSeconds(5));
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
