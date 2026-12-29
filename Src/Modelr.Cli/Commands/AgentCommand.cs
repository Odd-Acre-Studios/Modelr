using System.ComponentModel;
using System.Globalization;
using Modelr.Client;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Modelr.Cli.Commands;

/// <summary>For any command that asks the agent.</summary>
internal class AgentOptions : CommandSettings
{
    private const int UsualPort = 5280;

    [CommandOption("--port <NUMBER>")]
    [Description("Ask an agent on this computer, at this port")]
    public int? Port { get; init; }

    /// <summary>The one given, else the one Deploy/modelr says it was installed with, else the usual one.</summary>
    public int Way => Port ?? (int.TryParse(Environment.GetEnvironmentVariable("MODELR_PORT"), NumberStyles.None, CultureInfo.InvariantCulture, out int port)
        ? port
        : UsualPort);

    public override ValidationResult Validate() =>
        Way is > 0 and <= 65535 ? ValidationResult.Success() : ValidationResult.Error("The port should be from 1 to 65535.");
}

/// <summary>A command that asks the agent something.</summary>
internal abstract class AgentCommand<TOptions>(IAnsiConsole console, Surroundings around) : AsyncCommand<TOptions>
    where TOptions : AgentOptions
{
    protected IAnsiConsole Console { get; } = console;

    /// <summary>Only for commands that are there where the app is.</summary>
    protected Workplace Place => around.Place!;

    /// <summary>Whether it worked.</summary>
    protected abstract Task<bool> RunAsync(AgentConnection connection, TOptions options, CancellationToken cancellationToken);

    public override async Task<int> ExecuteAsync(CommandContext context, TOptions options, CancellationToken cancellationToken)
    {
        using AgentConnection connection = await around.ConnectAsync(options, Console.WriteLine, cancellationToken);
        return await RunAsync(connection, options, cancellationToken) ? 0 : 1;
    }
}

/// <summary>One that needs nothing but the connection.</summary>
internal abstract class AgentCommand(IAnsiConsole console, Surroundings around) : AgentCommand<AgentOptions>(console, around)
{
    protected abstract Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken);

    protected override Task<bool> RunAsync(AgentConnection connection, AgentOptions options, CancellationToken cancellationToken) =>
        RunAsync(connection.Client, cancellationToken);
}
