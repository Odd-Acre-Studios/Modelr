using System.Net;
using System.Net.Sockets;
using System.Text;
using Modelr.Core.Diagnostics;
using Modelr.Kit;

namespace Modelr.Agent.Network;

/// <summary>
/// The way out for every program the agent starts, so that one speed limit covers what they download too: Homebrew, git,
/// uv, Python packages, and model downloads made by the tools themselves. It only passes encrypted connections along
/// (HTTP CONNECT), slowed to the limit; it can't read them. It listens on 127.0.0.1 only.
/// </summary>
public sealed class LimitedProxy(DiagLog log) : IAsyncDisposable
{
    private const int Chunk = 64 * 1024;

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private Task _accepting = Task.CompletedTask;

    /// <summary>The ports it will connect to: the web's. Tests add their own.</summary>
    internal IReadOnlySet<int> Ports { get; init; } = new HashSet<int> { 443, 80 };

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>What a program needs to be told to use it. Both spellings: programs differ in which they read.</summary>
    public IReadOnlyDictionary<string, string?> Environment => new Dictionary<string, string?>
    {
        ["HTTPS_PROXY"] = $"http://127.0.0.1:{Port}",
        ["https_proxy"] = $"http://127.0.0.1:{Port}",
        ["NO_PROXY"] = "127.0.0.1,localhost",
        ["no_proxy"] = "127.0.0.1,localhost",
    };

    public void Start()
    {
        _listener.Start();
        _accepting = Task.Run(AcceptAsync);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        await _accepting.ConfigureAwait(false);
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                _ = Task.Run(() => RelayAsync(client));
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task RelayAsync(TcpClient client)
    {
        using (client)
        {
            NetworkStream from = client.GetStream();
            try
            {
                (string? host, int port) = await ReadConnectAsync(from).ConfigureAwait(false);
                if (host is null || !Ports.Contains(port))
                {
                    await ReplyAsync(from, "403 Forbidden").ConfigureAwait(false);
                    return;
                }
                using var server = new TcpClient();
                await server.ConnectAsync(host, port, _stop.Token).ConfigureAwait(false);
                await ReplyAsync(from, "200 Connection Established").ConfigureAwait(false);
                NetworkStream to = server.GetStream();
                using var done = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                // Up unlimited: it is small. Down under the limit: that is the download.
                Task up = CopyAsync(from, to, limited: false, done.Token);
                Task down = CopyAsync(to, from, limited: true, done.Token);
                await Task.WhenAny(up, down).ConfigureAwait(false);
                await done.CancelAsync().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The program or the site hung up, as they do.
            }
            catch (Exception exception)
            {
                log.Crashed("download relay", exception);
            }
        }
    }

    /// <summary>"CONNECT host:port HTTP/1.1" and its headers. Anything else is refused: only encrypted connections pass.</summary>
    private static async Task<(string? Host, int Port)> ReadConnectAsync(NetworkStream stream)
    {
        var header = new StringBuilder();
        byte[] one = new byte[1];
        while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (header.Length > 8192 || await stream.ReadAsync(one).ConfigureAwait(false) == 0)
                return (null, 0);
            header.Append((char)one[0]);
        }
        string[] request = header.ToString().Split("\r\n")[0].Split(' ');
        if (request is not ["CONNECT", var target, _])
            return (null, 0);
        int colon = target.LastIndexOf(':');
        if (colon < 1)
            return (null, 0);
        return int.TryParse(target[(colon + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int port)
            ? (target[..colon].Trim('[', ']'), port)
            : (null, 0);
    }

    private static Task ReplyAsync(NetworkStream stream, string status) =>
        stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n\r\n")).AsTask();

    private static async Task CopyAsync(Stream from, Stream to, bool limited, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[Chunk];
        int read;
        while ((read = await from.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (limited)
                await Bandwidth.UseAsync(read, cancellationToken).ConfigureAwait(false);
            await to.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }
}
