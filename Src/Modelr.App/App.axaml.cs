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
            var watch = new WindowWatch(host.Log);
            watch.Start();
            desktop.ShutdownRequested += (_, _) => watch.Dispose();
            // A mistake in a screen is logged and shown, and the app carries on: one button must never close the window.
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                host.Log.Crashed("UI thread", e.Exception);
                e.Handled = true;
                host.Report("Something went wrong: " + host.Log.Redactor.Redact(e.Exception.Message) + " It is in the log.");
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception error)
                    host.Log.Crashed("app", error);
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                host.Log.Crashed("background task", e.Exception);
                e.SetObserved();
            };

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
