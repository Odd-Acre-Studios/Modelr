using Modelr.Client;
using Modelr.Core.Api;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Modelr.Cli.Commands;

internal sealed class StatusCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken)
    {
        Console.Write(Report.Draw(await AgentReport.StatusAsync(client, cancellationToken)));
        return true;
    }
}

internal sealed class HealthCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken)
    {
        IReadOnlyList<ReportLine> lines = await FirstAsync(client, cancellationToken);
        if (!Console.Profile.Out.IsTerminal)
        {
            Console.Write(Report.Draw(lines)); // into a file or another program, once is enough
            return true;
        }
        await Console.Live(Report.Draw(lines)).StartAsync(async live =>
        {
            while (true)
            {
                live.Refresh();
                await Task.Delay(Every, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (cancellationToken.IsCancellationRequested)
                    return;
                if (await AgentReport.HealthAsync(client, cancellationToken) is { Count: > 0 } now)
                    live.UpdateTarget(Report.Draw(now));
            }
        });
        return true;
    }

    /// <summary>The agent has none to give for a moment after it starts.</summary>
    private static async Task<IReadOnlyList<ReportLine>> FirstAsync(AgentClient client, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (await AgentReport.HealthAsync(client, cancellationToken) is { Count: > 0 } lines)
                return lines;
            await Task.Delay(Every, cancellationToken);
        }
    }
}

internal sealed class CheckCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken)
    {
        (IReadOnlyList<ReportLine> lines, bool worked) = await AgentReport.CheckAsync(client, cancellationToken);
        Console.Write(Report.Draw(lines));
        return worked;
    }
}

internal sealed class UpdateCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken) =>
        AgentUpdate.RunAsync(client, Console.WriteLine, cancellationToken);
}

internal sealed class VersionCommand(IAnsiConsole console) : Command<AgentOptions>
{
    public override int Execute(CommandContext context, AgentOptions options, CancellationToken cancellationToken)
    {
        console.WriteLine(CommandLine.Version);
        return 0;
    }
}
