using System.Net;
using System.Net.Sockets;
using Modelr.Core.Api;
using Modelr.Core.Connection;
using Modelr.Core.Diagnostics;
using Modelr.TestSupport;

namespace Modelr.Platform.Tests;

public sealed class AgentLinkTests
{
    private static readonly ConnectionSettings Details = new()
    {
        Address = "192.0.2.10", User = "someone", Alias = "mac", SshProgram = @"C:\ssh\ssh.exe", SshConfig = @"C:\ssh\config",
    };

    [Fact]
    public async Task ItConnectsAndComesBackByItselfAfterTheAgentRestarts()
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        List<LinkStatus> seen = [];
        int readings = 0;
        await using var link = new AgentLink(_ => new DirectTunnel(agent.Port), Log());
        link.StateChanged += state => seen.Add(state.Status);
        link.Received += update => readings += update.Health is null ? 0 : 1;

        link.Use(Details);
        await UntilAsync(() => link.State.Status == LinkStatus.Connected && readings > 2);
        (await link.Client!.StatusAsync(Token)).Update.Current.Should().Be(Agent.AgentHost.Version);

        await agent.StopAsync();
        await UntilAsync(() => link.State.Status == LinkStatus.Waiting);
        link.State.Detail.Should().Contain("restarts");
        await agent.StartAgainAsync();
        int before = readings;
        await UntilAsync(() => link.State.Status == LinkStatus.Connected && readings > before);
        seen.Should().StartWith([LinkStatus.Connecting, LinkStatus.Connected, LinkStatus.Waiting]);
    }

    [Fact]
    public async Task WhenSshEndsItSaysWhyAndTriesAgain()
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        List<DirectTunnel> opened = [];
        await using var link = new AgentLink(_ =>
        {
            opened.Add(new DirectTunnel(agent.Port));
            return opened[^1];
        }, Log());
        link.Use(Details);
        await UntilAsync(() => link.State.Status == LinkStatus.Connected);

        opened[0].Break("The connection to the Mac was lost.");

        await UntilAsync(() => link.State.Status == LinkStatus.Waiting);
        link.State.Detail.Should().Be("The connection to the Mac was lost.");
        await UntilAsync(() => link.State.Status == LinkStatus.Connected && opened.Count == 2);
    }

    /// <summary>As after the PC sleeps: the connection looks open, but nothing comes any more.</summary>
    [Fact]
    public async Task AConnectionThatGoesQuietIsGivenUpOn()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        int port = ((IPEndPoint)silent.LocalEndpoint).Port;
        Task serving = ServeSilentlyAsync(silent);
        await using (var link = new AgentLink(_ => new DirectTunnel(port), Log()) { Silence = TimeSpan.FromSeconds(1) })
        {
            link.Use(Details);
            await UntilAsync(() => link.State is { Status: LinkStatus.Waiting, Detail: "The Mac went quiet." });
        }
        silent.Stop();
        await serving;
    }

    [Fact]
    public async Task WithoutDetailsItWaitsToBeSetUp()
    {
        await using var link = new AgentLink(_ => throw new InvalidOperationException("it shouldn't try"), Log());
        link.Use(new ConnectionSettings());
        await Task.Delay(200, Token);
        link.State.Status.Should().Be(LinkStatus.NotSetUp);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DiagLog Log() => new(new Nowhere(), new LogRedactor());

    /// <summary>Answers /update properly, then opens /events and says nothing.</summary>
    private static async Task ServeSilentlyAsync(TcpListener listener)
    {
        List<TcpClient> open = [];
        try
        {
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(Token);
                open.Add(client);
                _ = AnswerAsync(client);
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            open.ForEach(c => c.Dispose());
        }

        static async Task AnswerAsync(TcpClient client)
        {
            var reader = new StreamReader(client.GetStream());
            var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\r\n" };
            try
            {
                while (await reader.ReadLineAsync() is { } request)
                {
                    while (await reader.ReadLineAsync() is { Length: > 0 })
                    {
                    }
                    const string Update = """{"current":"0.1.0","state":"idle","available":false}""";
                    await writer.WriteAsync(request.Contains("/events", StringComparison.Ordinal)
                        ? "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n"
                        : $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Update.Length}\r\n\r\n{Update}");
                }
            }
            catch (IOException)
            {
                // The link gave up, as it should.
            }
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException("Waited too long.");
            await Task.Delay(20, Token);
        }
    }

    private sealed class Nowhere : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }
}
