using Avalonia;
using Modelr.Platform;
using Velopack;

namespace Modelr.App;

internal static class Program
{
    public static SingleInstance? Instance { get; private set; }

    /// <summary>Only the installed copy uses the real settings. Any other has its own, and can run beside it.</summary>
    public static bool IsDevCopy { get; private set; } = true;

    [STAThread]
    public static void Main(string[] args)
    {
        // First: Velopack's install, update and uninstall steps run here and end the program.
        // Uninstalling removes Start with Windows and the modelr command, which would otherwise point at nothing.
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ =>
        {
            new AutoStart().Forget(Environment.ProcessPath!);
            new CommandPath().Remove(CommandPath.FolderIn(AppContext.BaseDirectory));
        }).Run();
        IsDevCopy = !VelopackUpdater.IsRunningInstalled();

        Instance = SingleInstance.ForThisBuild(debug: IsDevCopy);
        if (!Instance.TryAcquire())
        {
            Instance.SignalActivate();
            Instance.Dispose();
            return;
        }
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
#if DEBUG
            .WithDeveloperTools()
#endif
            .LogToTrace();
}
