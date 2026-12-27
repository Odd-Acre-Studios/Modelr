using System.ComponentModel;
using System.Globalization;
using Modelr.Client;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Modelr.Cli.Commands;

internal class AgentOptions : CommandSettings
{
    private const int UsualPort = 5280;

    [CommandOption("--port <NUMBER>")]
    [Description("The agent's port, if it isn't the usual one")]
    public int? Port { get; init; }

    /// <summary>The one given, else the one Deploy/modelr says it was installed with, else the usual one.</summary>
    public int Way => Port ?? (int.TryParse(Environment.GetEnvironmentVariable("MODELR_PORT"), NumberStyles.None, CultureInfo.InvariantCulture, out int port)
        ? port
        : UsualPort);

    public override ValidationResult Validate() =>
        Way is > 0 and <= 65535 ? ValidationResult.Success() : ValidationResult.Error("The port should be from 1 to 65535.");
}

/// <summary>A command that asks the agent something.</summary>
internal abstract class AgentCommand(IAnsiConsole console) : AsyncCommand<AgentOptions>
{
    protected IAnsiConsole Console { get; } = console;

    protected abstract Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken);

    public override async Task<int> ExecuteAsync(CommandContext context, AgentOptions options, CancellationToken cancellationToken)
    {
        using var client = new AgentClient(options.Way);
        return await RunAsync(client, cancellationToken) ? 0 : 1;
    }
}
