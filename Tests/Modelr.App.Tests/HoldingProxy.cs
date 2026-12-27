using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Modelr.App.Tests;

/// <summary>Between the app and the agent: passes everything on, but can keep one answer back, as a slow network might.</summary>
internal sealed class HoldingProxy : IDisposable
{
    private readonly HttpListener _listener;
    private readonly HttpClient _agent;
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _delivered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _hold;

    public HoldingProxy(int agentPort)
    {
        _agent = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{agentPort}") };
        (_listener, Port) = Listen();
        _ = AcceptAsync();
    }

    public int Port { get; }

    /// <summary>Done once the agent has given the answer being kept back.</summary>
    public Task Held => _held.Task;

    /// <summary>Done once the app has been sent it after all.</summary>
    public Task Delivered => _delivered.Task;

    /// <summary>Told of every request as the app makes it: how, where, and what with.</summary>
    public Action<string, string, byte[]>? Seen { get; set; }

    /// <summary>Answers in the agent's place, given how and where: a status and some JSON, or null to let the agent answer.</summary>
    public Func<string, string, (int Status, string Json)?>? Instead { get; set; }

    /// <summary>Keeps back the next answer to this request, as it was when asked.</summary>
    public void HoldNext(string path) => Volatile.Write(ref _hold, path);

    public void Release() => _release.TrySetResult();

    public void Dispose()
    {
        Release();
        _listener.Close();
        _agent.Dispose();
    }

    private static (HttpListener Listener, int Port) Listen()
    {
        while (true)
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var listener = new HttpListener { Prefixes = { $"http://127.0.0.1:{port}/" } };
            try
            {
                listener.Start();
                return (listener, port);
            }
            catch (HttpListenerException)
            {
                // Taken since: another will do.
            }
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
                _ = PassOnAsync(await _listener.GetContextAsync().ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
        {
            // Closed.
        }
    }

    private async Task PassOnAsync(HttpListenerContext context)
    {
        try
        {
            string path = context.Request.RawUrl!;
            bool hold = Volatile.Read(ref _hold) is { } wanted && wanted == path && Interlocked.CompareExchange(ref _hold, null, wanted) == wanted;
            using var request = new HttpRequestMessage(new HttpMethod(context.Request.HttpMethod), path);
            var body = new MemoryStream();
            await context.Request.InputStream.CopyToAsync(body).ConfigureAwait(false);
            Seen?.Invoke(context.Request.HttpMethod, path, body.ToArray());
            if (Instead?.Invoke(context.Request.HttpMethod, path) is { } instead)
            {
                context.Response.StatusCode = instead.Status;
                context.Response.ContentType = "application/json";
                context.Response.Close(System.Text.Encoding.UTF8.GetBytes(instead.Json), willBlock: false);
                return;
            }
            if (context.Request.HasEntityBody)
            {
                request.Content = new ByteArrayContent(body.ToArray());
                request.Content.Headers.TryAddWithoutValidation("Content-Type", context.Request.ContentType);
            }
            using HttpResponseMessage answer = await _agent.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (hold)
            {
                await answer.Content.LoadIntoBufferAsync().ConfigureAwait(false);
                _held.TrySetResult();
                await _release.Task.ConfigureAwait(false);
            }
            context.Response.StatusCode = (int)answer.StatusCode;
            context.Response.ContentType = answer.Content.Headers.ContentType?.ToString();
            context.Response.SendChunked = true;
            using Stream from = await answer.Content.ReadAsStreamAsync().ConfigureAwait(false);
            byte[] buffer = new byte[16384];
            for (int read; (read = await from.ReadAsync(buffer).ConfigureAwait(false)) > 0;)
            {
                await context.Response.OutputStream.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                await context.Response.OutputStream.FlushAsync().ConfigureAwait(false);
            }
            context.Response.Close();
            if (hold)
                _delivered.TrySetResult();
        }
        catch (Exception exception) when (exception is HttpRequestException or HttpListenerException or IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            // One side has gone.
            context.Response.Abort();
        }
    }
}
