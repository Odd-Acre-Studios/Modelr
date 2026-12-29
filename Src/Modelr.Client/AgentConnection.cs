using System.ComponentModel;
using System.Text.Json;
using Modelr.Core.Connection;

namespace Modelr.Client;

/// <summary>There is no way to the agent. The message says why, and what to do.</summary>
public sealed class NotConnectedException(string message) : IOException(message);

/// <summary>
/// One connection for one thing to do, such as a command. The app keeps an <see cref="AgentLink"/> instead, which stays
/// connected. Both open the way and explain what is wrong with the same code.
/// </summary>
public sealed class AgentConnection : IDisposable
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(15);

    private readonly Func<TimeSpan, ITunnel>? _open;
    private ITunnel? _tunnel;

    private AgentConnection(AgentClient client, ITunnel? tunnel, Func<TimeSpan, ITunnel>? open) => (Client, _tunnel, _open) = (client, tunnel, open);

    /// <summary>The way to ask the agent things. Another one after <see cref="ReopenAsync"/>.</summary>
    public AgentClient Client { get; private set; }

    /// <summary>An agent on this computer. Whether it answers shows with the first thing asked.</summary>
    public static AgentConnection Here(int port) => new(new AgentClient(port), null, null);

    /// <summary>Opens the way to the Mac, and waits for the agent to answer.</summary>
    /// <param name="say">Told when it takes longer because the Mac is busy.</param>
    /// <exception cref="NotConnectedException">It couldn't be opened.</exception>
    public static async Task<AgentConnection> OpenAsync(ConnectionSettings settings, Func<ConnectionSettings, TimeSpan, ITunnel> open, Action<string> say,
        CancellationToken cancellationToken)
    {
        if (ConnectionRules.Problems(settings).Count > 0)
            throw new NotConnectedException("The connection to the Mac isn't set up yet. Do that in the Modelr app, under Settings.");
        ITunnel Way(TimeSpan patience) => open(settings, patience);
        (AgentClient client, ITunnel tunnel) = await ConnectAsync(Way, say, cancellationToken).ConfigureAwait(false);
        return new(client, tunnel, Way);
    }

    /// <summary>Connects again after the connection was lost, trying until it works.</summary>
    public async Task ReopenAsync(CancellationToken cancellationToken)
    {
        TimeSpan wait = TimeSpan.FromSeconds(1);
        while (true)
        {
            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            try
            {
                if (_open is null)
                {
                    await Client.UpdateAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }
                Client.Dispose();
                _tunnel?.Dispose();
                _tunnel = null;
                (Client, _tunnel) = await ConnectAsync(_open, _ => { }, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && AgentControl.IsLost(exception))
            {
                wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, LongestWait.Ticks));
            }
        }
    }

    public void Dispose()
    {
        Client.Dispose();
        _tunnel?.Dispose();
    }

    /// <summary>
    /// A busy Mac is tried a few times. Safe whatever the command: nothing is asked of the agent but how it is until this returns.
    /// </summary>
    private static async Task<(AgentClient, ITunnel)> ConnectAsync(Func<TimeSpan, ITunnel> open, Action<string> say, CancellationToken cancellationToken)
    {
        for (int tries = 0; ; tries++)
        {
            try
            {
                return await TryAsync(open, ConnectPatience.Tries[tries], cancellationToken).ConfigureAwait(false);
            }
            catch (NotConnectedException exception) when (exception.Message == SshText.Busy && tries + 1 < ConnectPatience.Tries.Count)
            {
                if (tries == 0)
                    say("The Mac is busy, still trying...");
            }
        }
    }

    private static async Task<(AgentClient, ITunnel)> TryAsync(Func<TimeSpan, ITunnel> open, TimeSpan patience, CancellationToken cancellationToken)
    {
        ITunnel tunnel;
        try
        {
            tunnel = open(patience);
        }
        catch (Win32Exception exception)
        {
            throw new NotConnectedException(AgentLink.NoSsh(exception));
        }
        var client = new AgentClient(tunnel.Port);
        try
        {
            await AgentLink.AnswerAsync(client, tunnel, patience, cancellationToken).ConfigureAwait(false);
            return (client, tunnel);
        }
        catch (Exception exception)
        {
            string? why = !cancellationToken.IsCancellationRequested && (AgentControl.IsLost(exception) || exception is JsonException)
                ? await AgentLink.ExplainAsync(exception, tunnel, cancellationToken).ConfigureAwait(false)
                : null;
            client.Dispose();
            tunnel.Dispose();
            if (why is not null)
                throw new NotConnectedException(why);
            throw;
        }
    }
}
