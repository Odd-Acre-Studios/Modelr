using System.Runtime.InteropServices;
using Modelr.Agent.Diagnostics;

namespace Modelr.Agent;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (AgentOptions.Parse(args) is not { } options)
        {
            await Console.Error.WriteLineAsync(AgentOptions.Usage);
            return 2;
        }

        using var sink = new FileDiagSink(Path.Combine(options.DataFolder, "logs"), alsoToConsole: true);
        await using AgentHost host = AgentHost.CreateReal(options, sink);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
                host.Log.Crashed("agent", error);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => host.Log.Crashed("background task", e.Exception);

        var stop = new TaskCompletionSource();
        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.TrySetResult();
        }
        // SIGTERM is how macOS stops a daemon; SIGINT is Ctrl+C.
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);

        await host.StartAsync();
        await stop.Task;
        return 0;
    }
}
