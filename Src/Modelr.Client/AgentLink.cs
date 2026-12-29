using System.ComponentModel;
using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Core.Connection;
using Modelr.Core.Diagnostics;

namespace Modelr.Client;

/// <summary>
/// Keeps the app connected to the agent: opens the way, listens, and starts again by itself after sleep, a lost network or
/// an agent update. Its events come from its own thread.
/// </summary>
public sealed class AgentLink(Func<ConnectionSettings, TimeSpan, ITunnel> open, DiagLog log) : IAsyncDisposable
{
    /// <summary>For signing in and the agent's first answer, once the Mac has answered.</summary>
    private static readonly TimeSpan FirstAnswer = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private CancellationTokenSource _stop = new();
    private Task _running = Task.CompletedTask;

    /// <summary>The agent says how it is every few seconds, so a longer silence means it has gone.</summary>
    public TimeSpan Silence { get; init; } = TimeSpan.FromSeconds(20);

    public TimeSpan LongestWait { get; init; } = TimeSpan.FromSeconds(15);

    public LinkState State { get; private set; } = new(LinkStatus.NotSetUp);

    /// <summary>The way to ask the agent things, while connected.</summary>
    public AgentClient? Client { get; private set; }

    public event Action<LinkState>? StateChanged;

    public event Action<AgentEvent>? Received;

    /// <summary>Connects with these settings from now on, ending any connection there was.</summary>
    public void Use(ConnectionSettings settings)
    {
        lock (_gate)
        {
            _stop.Cancel();
            _stop = new CancellationTokenSource();
            CancellationToken token = _stop.Token;
            Task before = _running;
            _running = Task.Run(async () =>
            {
                await before.ConfigureAwait(false);
                await RunAsync(settings, token).ConfigureAwait(false);
            }, CancellationToken.None);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task running;
        lock (_gate)
        {
            _stop.Cancel();
            running = _running;
        }
        await running.ConfigureAwait(false);
    }

    private async Task RunAsync(ConnectionSettings settings, CancellationToken cancellationToken)
    {
        if (ConnectionRules.Problems(settings).Count > 0)
        {
            Set(new LinkState(LinkStatus.NotSetUp));
            return;
        }
        TimeSpan wait = TimeSpan.FromSeconds(1);
        string? last = null;
        Set(new LinkState(LinkStatus.Connecting));
        while (!cancellationToken.IsCancellationRequested)
        {
            bool connected = false;
            string problem;
            try
            {
                problem = await ConnectAsync(settings, ConnectPatience.After(last), () => connected = true, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Win32Exception exception)
            {
                problem = NoSsh(exception);
            }
            finally
            {
                Client?.Dispose();
                Client = null;
            }
            if (cancellationToken.IsCancellationRequested)
                return;
            last = problem;
            Set(new LinkState(LinkStatus.Waiting, problem));
            // Quickly at first, as after an agent update, then less often.
            wait = connected ? TimeSpan.FromSeconds(1) : TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, LongestWait.Ticks));
            await Task.Delay(wait, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Connects and listens until it ends, and returns why it ended.</summary>
    private async Task<string> ConnectAsync(ConnectionSettings settings, TimeSpan patience, Action connected, CancellationToken cancellationToken)
    {
        using ITunnel tunnel = open(settings, patience);
        var client = new AgentClient(tunnel.Port);
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = tunnel.Closed.ContinueWith(_ => Cancel(ended), TaskScheduler.Default);
        try
        {
            await AnswerAsync(client, tunnel, patience, ended.Token).ConfigureAwait(false);
            Client = client;
            connected();
            Set(new LinkState(LinkStatus.Connected));
            await ListenAsync(client, ended.Token).ConfigureAwait(false);
            return "The agent ended the connection, as it does when it restarts.";
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or IOException or OperationCanceledException or TimeoutException or JsonException)
        {
            if (Client is null)
                client.Dispose();
            return await ExplainAsync(exception, tunnel, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static string NoSsh(Win32Exception exception) => "That ssh program couldn't be started: " + exception.Message;

    /// <summary>Why connecting failed, or the connection ended.</summary>
    internal static async Task<string> ExplainAsync(Exception exception, ITunnel tunnel, CancellationToken cancellationToken)
    {
        // What was going through ssh can fail a moment before ssh itself ends and says why.
        if (await Task.WhenAny(tunnel.Closed, Task.Delay(TimeSpan.FromSeconds(1), cancellationToken)).ConfigureAwait(false) == tunnel.Closed)
            return await tunnel.Closed.ConfigureAwait(false);
        return exception is TimeoutException
            ? exception.Message
            : "The Mac is reachable, but the agent isn't answering. Check that it's installed and that the port is right.";
    }

    /// <summary>Waits for ssh to sign in and the agent to answer.</summary>
    internal static async Task AnswerAsync(AgentClient client, ITunnel tunnel, TimeSpan patience, CancellationToken cancellationToken)
    {
        DateTime until = DateTime.UtcNow + patience + FirstAnswer;
        while (true)
        {
            try
            {
                await client.UpdateAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (HttpRequestException) when (DateTime.UtcNow < until && !tunnel.Closed.IsCompleted)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task ListenAsync(AgentClient client, CancellationToken cancellationToken)
    {
        using var silent = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        silent.CancelAfter(Silence);
        try
        {
            await foreach (AgentEvent update in client.EventsAsync(silent.Token).ConfigureAwait(false))
            {
                silent.CancelAfter(Silence);
                Received?.Invoke(update);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The Mac went quiet.");
        }
    }

    private void Set(LinkState state)
    {
        if (state == State)
            return;
        State = state;
        log.LinkChanged(state.Status.ToString(), state.Detail);
        StateChanged?.Invoke(state);
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // It had ended for another reason already.
        }
    }
}
