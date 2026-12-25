using System.Net;
using System.Net.Sockets;
using Modelr.Agent;
using Modelr.Agent.Mac;
using Modelr.Core.Diagnostics;
using Modelr.Core.Health;
using Modelr.Platform;

namespace Modelr.TestSupport;

/// <summary>The real agent, on this PC, standing in for a Mac. Used by the app's tests too.</summary>
internal sealed class LocalAgent : IAsyncDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"));
    private AgentHost? _host;

    private HttpListener? _releases;

    /// <summary>One the system gives it when it first starts, as one picked beforehand can be taken meanwhile. The same after a
    /// restart, as it is on the Mac.</summary>
    public int Port { get; private set; }

    public FakeMac Mac { get; } = new();

    /// <summary>A newer version to offer, whose download then fails.</summary>
    public string? Offered { get; private init; }

    public static async Task<LocalAgent> StartAsync(string? offered = null)
    {
        var agent = new LocalAgent { Offered = offered };
        await agent.StartAgainAsync();
        return agent;
    }

    public async Task StartAgainAsync()
    {
        var options = new AgentOptions(_folder) { Port = Port, HealthEvery = TimeSpan.FromMilliseconds(200), WatchedHealthEvery = TimeSpan.FromMilliseconds(100) };
        if (Offered is not null)
            options = options with { InstallFolder = Install(), LatestRelease = Releases(), ReleaseFiles = "http://127.0.0.1:1/{0}/{1}" };
        _host = new AgentHost(options, new Quiet(), Mac, _ => new NoModels());
        await _host.StartAsync();
        Port = _host.Port;
    }

    private string Install()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "versions", AgentHost.Version));
        File.WriteAllText(Path.Combine(_folder, "current"), AgentHost.Version);
        return _folder;
    }

    private string Releases()
    {
        int port = FreePort();
        _releases = new HttpListener { Prefixes = { $"http://127.0.0.1:{port}/" } };
        _releases.Start();
        _ = AnswerAsync(_releases, $$"""{"tag_name":"v{{Offered}}"}""");
        return $"http://127.0.0.1:{port}/";
    }

    private static async Task AnswerAsync(HttpListener listener, string answer)
    {
        try
        {
            while (true)
            {
                HttpListenerContext context = await listener.GetContextAsync();
                context.Response.OutputStream.Write(System.Text.Encoding.UTF8.GetBytes(answer));
                context.Response.Close();
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
        {
            // Closed.
        }
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    /// <summary>Straight to the agent, to check what it really holds.</summary>
    public AgentClient Client() => new(Port);

    public async Task StopAsync()
    {
        if (_host is not null)
            await _host.DisposeAsync();
        _host = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _releases?.Close();
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class Quiet : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }

    private sealed class NoModels : ILanguageModels
    {
        public Task<IReadOnlyList<string>> LoadedAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);

        public Task UnloadAsync(Action<string> say, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

internal sealed class FakeMac : IMachine
{
    private int _reads;

    public int? Heat { get; set; } = 0;

    public Task<int?> ReadHeatAsync(CancellationToken cancellationToken) => Task.FromResult(Heat);

    public Task<HealthReading> ReadHealthAsync(string folder, CancellationToken cancellationToken)
    {
        double wave = 50 + 35 * Math.Sin(_reads++ / 4.0);
        return Task.FromResult(new HealthReading(DateTimeOffset.UtcNow)
        {
            CpuPercent = wave,
            GpuPercent = 100 - wave,
            MemoryUsedBytes = 41L << 30,
            MemoryTotalBytes = 64L << 30,
            MemoryPressure = MemoryPressure.Warning,
            DiskFreeBytes = 300L << 30,
            DiskTotalBytes = 926L << 30,
        });
    }

    public string? FindRunning(IReadOnlyList<string> programs) => null;

    public long FreeBytes(string folder) => 300L << 30;
}

/// <summary>Straight to a port on this PC, where the real one goes through ssh.</summary>
internal sealed class DirectTunnel(int port) : ITunnel
{
    private readonly TaskCompletionSource<string> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Port => port;

    public Task<string> Closed => _closed.Task;

    public void Break(string reason) => _closed.TrySetResult(reason);

    public void Dispose() => _closed.TrySetResult("");
}
