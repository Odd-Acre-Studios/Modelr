using System.Diagnostics;
using System.Runtime.InteropServices;
using Modelr.Files;

namespace Modelr.Agent;

internal static class Program
{
    /// <summary>Tells Deploy/start.sh that a new version is in place and should be started.</summary>
    public const int RestartCode = 75;

    public static async Task<int> Main(string[] args)
    {
        using var stopping = new CancellationTokenSource();
        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stopping.Cancel();
        }
        // SIGTERM is how macOS stops a daemon; SIGINT is Ctrl+C.
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);

        return args is [var command, .. var rest] && !command.StartsWith('-')
            ? await CommandAsync(command, rest, stopping.Token)
            : await ServeAsync(args, stopping.Token);
    }

    /// <summary>
    /// Its version, which installing and updating ask for. Any other command is for modelr-cli beside it: a Mac installed before
    /// there was one still has a "modelr" that comes here, until this version has proved itself and replaces it.
    /// </summary>
    private static async Task<int> CommandAsync(string command, string[] args, CancellationToken cancellationToken)
    {
        if (command == "version")
        {
            Console.WriteLine(AgentHost.Version);
            return 0;
        }
        using var program = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "modelr-cli"), [command, .. args]))!;
        // Ctrl+C reaches it too: it stops by itself, and says how it ended.
        await program.WaitForExitAsync(CancellationToken.None);
        return program.ExitCode;
    }

    private static async Task<int> ServeAsync(string[] args, CancellationToken stopping)
    {
        if (AgentOptions.Parse(args) is not { } options)
        {
            await Console.Error.WriteLineAsync(AgentOptions.Usage);
            return 2;
        }

        using var sink = new FileDiagSink(Path.Combine(options.DataFolder, "logs"), "agent", alsoToConsole: options.InstallFolder is null);
        await using AgentHost host = AgentHost.CreateReal(options, sink);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
                host.Log.Crashed("agent", error);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => host.Log.Crashed("background task", e.Exception);

        try
        {
            await host.StartAsync();
        }
        catch (IOException exception)
        {
            // The port is taken, most likely. Say so where it will be found, and end tidily.
            host.Log.Crashed("starting", exception);
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
        await Task.WhenAny(host.Updates.Restart, Task.Delay(Timeout.Infinite, stopping));
        return host.Updates.Restart.IsCompleted ? RestartCode : 0;
    }
}
