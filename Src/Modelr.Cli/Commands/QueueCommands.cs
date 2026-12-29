using System.ComponentModel;
using Modelr.Client;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Modelr.Cli.Commands;

internal sealed class QueueCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken)
    {
        Console.Write(Report.Draw(await AgentReport.QueueLinesAsync(client, cancellationToken)));
        return true;
    }
}

internal sealed class PauseCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken) =>
        Answers.Say(Console, await new AgentControl(() => client, Place.Log).PauseAsync(true), "Paused. A job that is running goes on to its end.");
}

internal sealed class ResumeCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken) =>
        Answers.Say(Console, await new AgentControl(() => client, Place.Log).PauseAsync(false), "The queue goes on.");
}

internal sealed class JobOptions : AgentOptions
{
    [CommandArgument(0, "<JOB>")]
    [Description("The six letters and digits before it in: modelr queue")]
    public string Job { get; init; } = "";
}

internal sealed class CancelCommand(IAnsiConsole console, Surroundings around) : AgentCommand<JobOptions>(console, around)
{
    protected override async Task<bool> RunAsync(AgentConnection connection, JobOptions options, CancellationToken cancellationToken) =>
        Answers.Say(Console, await new AgentControl(() => connection.Client, Place.Log).CancelByShortIdAsync(options.Job), "Canceled.");
}

internal sealed class OutputCommand(IAnsiConsole console, Surroundings around) : AgentCommand<JobOptions>(console, around)
{
    protected override async Task<bool> RunAsync(AgentConnection connection, JobOptions options, CancellationToken cancellationToken)
    {
        Answer<IReadOnlyList<string>> output = await new AgentControl(() => connection.Client, Place.Log).OutputAsync(options.Job);
        if (!output.Worked)
        {
            Console.WriteLine(output.Problem ?? "The connection to the Mac was lost.");
            return false;
        }
        foreach (string line in output.Value!)
            Console.WriteLine(line);
        return true;
    }
}

internal sealed class ResultsCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken)
    {
        Console.Write(Report.Draw(await Place.Keeper.ReportAsync(client, cancellationToken)));
        return true;
    }
}

internal sealed class SaveCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken) =>
        Place.Keeper.SaveMissingAsync(client, line => Console.Write(Report.Draw([line])), cancellationToken);
}

internal static class Answers
{
    public static bool Say(IAnsiConsole console, Answer<bool> answer, string worked)
    {
        console.WriteLine(answer.Worked ? worked : answer.Problem ?? "The connection to the Mac was lost.");
        return answer.Worked;
    }
}
