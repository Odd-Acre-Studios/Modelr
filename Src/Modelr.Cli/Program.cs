using System.Runtime.InteropServices;
#if WINDOWS
using Modelr.Client;
using Modelr.Platform;
#endif

namespace Modelr.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var stopping = new CancellationTokenSource();
        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stopping.Cancel();
        }
        // SIGINT is Ctrl+C.
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
#if WINDOWS
        // Names and prompts can hold any letter, which an old Windows code page can't show. The window's own is put back after.
        System.Text.Encoding before = Console.OutputEncoding;
        if (!Console.IsOutputRedirected)
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        try
        {
            // Beside the installed app, its settings. Any other copy has its own, as the app's does.
            using var place = new Workplace(AppPaths.ForCurrentUser(dev: !VelopackUpdater.IsInstalledIn(AppContext.BaseDirectory)), "modelr-cli");
            return await RunAsync(new OnThePc(place, SshTunnel.Open));
        }
        finally
        {
            if (!Console.IsOutputRedirected)
                Console.OutputEncoding = before;
        }
#else
        return await RunAsync(new OnTheMac());
#endif

        Task<int> RunAsync(Surroundings around) =>
            CommandLine.RunAsync(args, CommandLine.Screen(Console.Out, !Console.IsOutputRedirected), around, stopping.Token);
    }
}
