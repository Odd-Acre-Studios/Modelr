using System.Runtime.InteropServices;
using Modelr.Agent.Commands;
using Modelr.Agent.Diagnostics;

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

    private static async Task<int> CommandAsync(string command, string[] args, CancellationToken cancellationToken)
    {
        if (command == "version")
        {
            Console.WriteLine(AgentHost.Version);
            return 0;
        }
        int port = args is ["--port", var text] && int.TryParse(text, out int given) ? given : AgentOptions.DefaultPort;
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        try
        {
            return await new AgentCommands(http, Console.Out).RunAsync(command, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 130;
        }
    }

    private static async Task<int> ServeAsync(string[] args, CancellationToken stopping)
    {
        if (AgentOptions.Parse(args) is not { } options)
        {
            await Console.Error.WriteLineAsync(AgentOptions.Usage);
            return 2;
        }

        using var sink = new FileDiagSink(Path.Combine(options.DataFolder, "logs"), alsoToConsole: options.InstallFolder is null);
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
