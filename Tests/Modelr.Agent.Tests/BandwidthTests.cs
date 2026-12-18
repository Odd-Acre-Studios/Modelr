using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Modelr.Agent.Network;
using Modelr.Core.Diagnostics;
using Modelr.Kit;

namespace Modelr.Agent.Tests;

/// <summary>The one speed limit, shared by every download at once. Not in parallel with other tests: the limit is the agent's own.</summary>
[Collection(nameof(BandwidthTests))]
[CollectionDefinition(nameof(BandwidthTests), DisableParallelization = true)]
public sealed class BandwidthTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SeveralDownloadsTogetherStayUnderOneLimit()
    {
        Bandwidth.BytesPerSecond = 1_000_000;
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            for (int i = 0; i < 10; i++)
                await Bandwidth.UseAsync(100_000, Token);
        }, Token)));
        clock.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(2.5), "3 MB in all, at 1 MB a second");

        Bandwidth.BytesPerSecond = 0;
        clock.Restart();
        await Bandwidth.UseAsync(1_000_000_000, Token);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(100), "no limit");
    }

    /// <summary>A program's download, through the agent's relay, as git or Homebrew would make it, comes slowed to the limit.</summary>
    [Fact]
    public async Task AProgramsDownloadThroughTheRelayIsSlowedToTheLimit()
    {
        byte[] file = new byte[2_000_000];
        Random.Shared.NextBytes(file);
        using var site = new TcpListener(IPAddress.Loopback, 0);
        site.Start();
        int sitePort = ((IPEndPoint)site.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            using TcpClient visitor = await site.AcceptTcpClientAsync(Token);
            await visitor.GetStream().WriteAsync(file, Token);
        }, Token);
        await using var relay = new LimitedProxy(new DiagLog(new MemorySink(), new LogRedactor())) { Ports = new HashSet<int> { sitePort } };
        relay.Start();
        relay.Environment["HTTPS_PROXY"].Should().Be($"http://127.0.0.1:{relay.Port}");
        Bandwidth.BytesPerSecond = 1_000_000;

        using var program = new TcpClient();
        await program.ConnectAsync(IPAddress.Loopback, relay.Port, Token);
        NetworkStream stream = program.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT 127.0.0.1:{sitePort} HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"), Token);
        var clock = Stopwatch.StartNew();
        byte[] got = new byte[file.Length + 64];
        int have = 0, read;
        while ((read = await stream.ReadAsync(got.AsMemory(have), Token)) > 0)
            have += read;

        string reply = Encoding.ASCII.GetString(got, 0, 40);
        reply.Should().StartWith("HTTP/1.1 200");
        int start = Encoding.ASCII.GetString(got, 0, 64).IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4;
        got.AsSpan(start, have - start).ToArray().Should().Equal(file, "it arrives whole");
        clock.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.5), "2 MB at 1 MB a second");
    }

    [Fact]
    public async Task TheRelayOnlyPassesEncryptedConnectionsToTheWeb()
    {
        await using var relay = new LimitedProxy(new DiagLog(new MemorySink(), new LogRedactor()));
        relay.Start();
        foreach (string request in (string[])["CONNECT 127.0.0.1:22 HTTP/1.1", "GET http://example.invalid/ HTTP/1.1"])
        {
            using var program = new TcpClient();
            await program.ConnectAsync(IPAddress.Loopback, relay.Port, Token);
            await program.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request + "\r\n\r\n"), Token);
            byte[] reply = new byte[64];
            int read = await program.GetStream().ReadAsync(reply, Token);
            Encoding.ASCII.GetString(reply, 0, read).Should().StartWith("HTTP/1.1 403", request);
        }
    }

    public void Dispose() => Bandwidth.BytesPerSecond = 0;
}
