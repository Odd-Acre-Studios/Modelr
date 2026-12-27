using System.Runtime.InteropServices;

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
        return await CommandLine.RunAsync(args, CommandLine.Screen(Console.Out, !Console.IsOutputRedirected), stopping.Token);
    }
}
