using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Modelr.Core.Api;

namespace Modelr.Agent.Jobs;

/// <summary>Live updates to whoever is listening. A listener that can't keep up loses the oldest, and never slows a job.</summary>
public sealed class EventHub
{
    private const int MostWaiting = 2000;

    private readonly Lock _gate = new();
    private readonly List<Channel<AgentEvent>> _listeners = [];
    private bool _closed;

    public bool HasListeners
    {
        get
        {
            lock (_gate)
                return _listeners.Count > 0;
        }
    }

    public void Send(AgentEvent update)
    {
        lock (_gate)
        {
            foreach (Channel<AgentEvent> listener in _listeners)
                listener.Writer.TryWrite(update);
        }
    }

    /// <param name="first">How things are now. Asked for once listening, so nothing falls in between.</param>
    public async IAsyncEnumerable<AgentEvent> ListenAsync(
        Func<AgentEvent> first, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<AgentEvent>(
            new BoundedChannelOptions(MostWaiting) { FullMode = BoundedChannelFullMode.DropOldest });
        lock (_gate)
        {
            if (_closed)
                yield break;
            _listeners.Add(channel);
        }
        try
        {
            yield return first();
            await foreach (AgentEvent update in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return update;
        }
        finally
        {
            lock (_gate)
                _listeners.Remove(channel);
        }
    }

    /// <summary>Ends every listener, so open connections don't hold up stopping.</summary>
    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            foreach (Channel<AgentEvent> listener in _listeners)
                listener.Writer.TryComplete();
        }
    }
}
