using Modelr.Client;

namespace Modelr.Agent.Commands;

/// <summary>
/// What you can type on the Mac, such as <c>modelr status</c>. Only which command, and printing: what each does, and says, is
/// in Modelr.Client, which asks the running agent, so it shows what is really going on.
/// </summary>
internal sealed class AgentCommands(AgentClient client, TextWriter output)
{
    public const string Usage = """
        modelr status     the version, the queue, and what is keeping it from updating, if anything
        modelr health     live gauges; Ctrl+C to stop
        modelr check      look for a newer version now
        modelr update     look, and install a newer version if there is one
        modelr version    the installed version, even if the agent isn't running
        """;

    private static readonly TimeSpan HealthEvery = TimeSpan.FromSeconds(2);

    public async Task<int> RunAsync(string command, CancellationToken cancellationToken)
    {
        try
        {
            switch (command)
            {
                case "status":
                    Write(await AgentReport.StatusAsync(client, cancellationToken));
                    return 0;
                case "health":
                    await HealthAsync(cancellationToken);
                    return 0;
                case "check":
                    (IReadOnlyList<string> lines, bool worked) = await AgentReport.CheckAsync(client, cancellationToken);
                    Write(lines);
                    return worked ? 0 : 1;
                case "update":
                    return await AgentUpdate.RunAsync(client, output.WriteLine, cancellationToken) ? 0 : 1;
                default:
                    await output.WriteLineAsync(Usage);
                    return command == "help" ? 0 : 2;
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && (exception is AgentException || AgentControl.IsLost(exception)))
        {
            await output.WriteLineAsync($"Version {AgentHost.Version} is installed, but it isn't answering.");
            await output.WriteLineAsync("If it was just started or updated, try again in a moment.");
            await output.WriteLineAsync("Its log is data/logs/agent.log, and anything from before it started is in data/logs/start.log.");
            return 1;
        }
    }

    private async Task HealthAsync(CancellationToken cancellationToken)
    {
        bool drawn = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            IReadOnlyList<string> lines = await AgentReport.HealthAsync(client, cancellationToken);
            if (lines.Count > 0)
            {
                if (Console.IsOutputRedirected)
                {
                    Write(lines);
                    return; // into a file or another program, once is enough
                }
                // Back to the top of the last drawing, then over it, clearing what was longer before.
                if (drawn)
                    await output.WriteAsync($"\u001b[{lines.Count}A");
                Write(lines.Select(line => line + "\u001b[K"));
                drawn = true;
            }
            await Task.Delay(HealthEvery, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private void Write(IEnumerable<string> lines)
    {
        foreach (string line in lines)
            output.WriteLine(line);
    }
}
