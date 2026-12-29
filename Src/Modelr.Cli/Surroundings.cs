using Modelr.Cli.Commands;
using Modelr.Client;
using Modelr.Core.Connection;

namespace Modelr.Cli;

/// <summary>What differs between the computers the commands run on: the way to the agent, and what else can be done there.</summary>
internal abstract class Surroundings
{
    /// <summary>The settings and results of the app here, for making things. Null on the Mac, which only looks after the agent.</summary>
    public virtual Workplace? Place => null;

    /// <param name="say">Told when it takes longer than it should.</param>
    public abstract Task<AgentConnection> ConnectAsync(AgentOptions options, Action<string> say, CancellationToken cancellationToken);

    /// <summary>What to say when the agent couldn't be asked.</summary>
    public abstract IReadOnlyList<string> Explain(Exception exception);
}

/// <summary>On the Mac, where the agent runs.</summary>
internal sealed class OnTheMac : Surroundings
{
    public override Task<AgentConnection> ConnectAsync(AgentOptions options, Action<string> say, CancellationToken cancellationToken) =>
        Task.FromResult(AgentConnection.Here(options.Way));

    public override IReadOnlyList<string> Explain(Exception exception) =>
    [
        $"Version {CommandLine.Version} is installed, but it isn't answering.",
        "If it was just started or updated, try again in a moment.",
        "Its log is data/logs/agent.log, and anything from before it started is in data/logs/start.log.",
    ];
}

/// <summary>On the PC, beside the app: with its connection to the Mac, its settings and its results.</summary>
internal sealed class OnThePc(Workplace place, Func<ConnectionSettings, TimeSpan, ITunnel> open) : Surroundings
{
    public override Workplace Place => place;

    public override Task<AgentConnection> ConnectAsync(AgentOptions options, Action<string> say, CancellationToken cancellationToken) => options.Port is { } port
        ? Task.FromResult(AgentConnection.Here(port))
        : AgentConnection.OpenAsync(place.Preferences.Current.Connection, open, say, cancellationToken);

    public override IReadOnlyList<string> Explain(Exception exception) =>
        [exception is AgentException or NotConnectedException ? exception.Message : "The connection to the Mac was lost."];
}
