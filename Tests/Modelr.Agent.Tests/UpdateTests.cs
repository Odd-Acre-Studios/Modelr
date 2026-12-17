using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Modelr.Agent.Updates;
using Modelr.Core.Api;
using Modelr.Core.Jobs;

namespace Modelr.Agent.Tests;

/// <summary>Updating from a stand-in for GitHub, and Deploy/start.sh going back from a version that doesn't work.</summary>
public sealed class UpdateTests : IDisposable
{
    private const string Newer = "9.9.9";

    private readonly string _root = Directory.CreateDirectory(TestAgent.NewFolder()).FullName;
    private readonly FakeReleases _releases = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ItSaysWhichVersionItIsOnAndWhetherThereIsANewerOne()
    {
        Install(AgentHost.Version);
        await using TestAgent agent = await StartAsync();
        (await CheckAsync(agent)).Should().Match<UpdateView>(u => u.Current == AgentHost.Version && u.Latest == AgentHost.Version && !u.Available && u.Holdup == null);

        _releases.Latest = Newer;
        (await CheckAsync(agent)).Should().Match<UpdateView>(u => u.Latest == Newer && u.Available && u.CheckedUtc != null);
        (await agent.GetAsync<StatusView>("/status")).Update.Latest.Should().Be(Newer);
    }

    [Fact]
    public async Task ItSaysWhyItCantCheckOrUpdate()
    {
        Install(AgentHost.Version);
        await using TestAgent agent = await StartAsync();
        _releases.Latest = null;
        (await CheckAsync(agent)).Holdup.Should().Contain("Couldn't check for updates");

        _releases.Latest = Newer;
        _releases.Package = [1, 2, 3];
        _releases.Checksum = new string('0', 64);
        (await UpdateAsync(agent)).Holdup.Should().Contain("the download was damaged");
        Directory.EnumerateDirectories(Path.Combine(_root, "versions")).Select(Path.GetFileName).Should().Equal([AgentHost.Version], "nothing is left behind");
        (await CheckAsync(agent)).Holdup.Should().Contain("damaged", "checking again doesn't hide why the last try failed");

        await using TestAgent notInstalled = await TestAgent.StartAsync();
        (await notInstalled.GetAsync<UpdateView>("/update")).Holdup.Should().Contain("wasn't installed");
    }

    [Fact]
    public async Task AVersionThatFailedIsMentionedOnlyUntilThereIsANewerOne()
    {
        Install(AgentHost.Version);
        File.WriteAllText(Path.Combine(_root, "failed"), Newer);
        _releases.Latest = Newer;
        await using TestAgent agent = await StartAsync();
        (await CheckAsync(agent)).Holdup.Should().StartWith(Newer + " didn't start properly");
        _releases.Latest = "9.9.10";
        (await CheckAsync(agent)).Holdup.Should().BeNull();
    }

    [Fact]
    public async Task AnUpdateWaitsForTheRunningJobAndSaysSo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in for a new version is a shell script.");
        Install(AgentHost.Version);
        _releases.Offer(Newer, $"#!/bin/sh\necho {Newer}\n");
        await using TestAgent agent = await StartAsync();
        string running = await agent.QueueFakeAsync("sleep");
        string next = await agent.QueueFakeAsync();
        await agent.LineAsync(running, "sleeping");

        await agent.PostAsync("/update");
        UpdateView waiting = null!;
        await TestAgent.UntilAsync(async () => (waiting = await agent.GetAsync<UpdateView>("/update")).State == UpdateState.WaitingForJob, "it is ready");
        waiting.Holdup.Should().Contain(running);
        agent.Host.Updates.Restart.IsCompleted.Should().BeFalse();

        await agent.PostAsync($"/jobs/{running}/cancel");
        await agent.Host.Updates.Restart.WaitAsync(TimeSpan.FromSeconds(20), Token);
        (await agent.JobAsync(next)).Job.State.Should().Be(JobState.Queued, "it runs once the new version is up");
        (Text("current"), Text("previous"), Text("trying")).Should().Be((Newer, AgentHost.Version, Newer));
    }

    [Fact]
    public async Task AVersionThatWontRunOnThisMacIsNeverSwitchedTo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in for a new version is a shell script.");
        Install(AgentHost.Version);
        _releases.Offer(Newer, "#!/bin/sh\nexit 9\n");
        await using TestAgent agent = await StartAsync();
        (await UpdateAsync(agent)).Holdup.Should().Contain("doesn't run on this Mac").And.Contain("code 9");
        Text("current").Should().Be(AgentHost.Version);
        (await agent.RunFakeAsync()).Job.State.Should().Be(JobState.Succeeded, "the queue isn't left held");
    }

    [Fact]
    public async Task ANewVersionThatRunsIsKeptAndOldOnesAreClearedOut()
    {
        Install("0.0.1");
        Install("0.0.2");
        Install(AgentHost.Version);
        File.WriteAllText(Path.Combine(_root, "previous"), "0.0.2");
        File.WriteAllText(Path.Combine(_root, "trying"), AgentHost.Version);
        File.WriteAllText(Path.Combine(_root, "versions", AgentHost.Version, "start.sh"), "new starter");
        await using TestAgent agent = await StartAsync();
        await TestAgent.UntilAsync(() => Task.FromResult(!File.Exists(Path.Combine(_root, "trying"))), "it is confirmed");
        await TestAgent.UntilAsync(() => Task.FromResult(!Directory.Exists(Path.Combine(_root, "versions", "0.0.1"))), "the oldest goes");
        Directory.Exists(Path.Combine(_root, "versions", "0.0.2")).Should().BeTrue("it is the one to go back to");
        Text("start.sh").Should().Be("new starter");
    }

    [Theory]
    [InlineData("exit 1", "a crash")]
    [InlineData("sleep 100", "hanging")]
    public async Task TheStarterGoesBackFromAVersionThatDoesntWork(string body, string problem)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The starter is a macOS script.");
        Fake("1.0.1", body);
        Fake("1.0.0", "echo started > \"$(dirname \"$0\")/ran\"; sleep 100");
        new InstallFolder(_root).SwitchTo("1.0.1");

        using Process starter = Starter(trialSeconds: 2);
        await TestAgent.UntilAsync(() => Task.FromResult(File.Exists(Path.Combine(_root, "versions", "1.0.0", "ran"))), "the old one is back after " + problem);

        (Text("current"), Text("failed"), File.Exists(Path.Combine(_root, "trying"))).Should().Be(("1.0.0", "1.0.1", false));
        starter.HasExited.Should().BeFalse();
        await StopAsync(starter);
    }

    [Fact]
    public async Task TheStarterMovesOnToANewVersionAndPassesOnBeingStopped()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The starter is a macOS script.");
        Fake("1.0.1", "rm \"$4/trying\"; trap 'echo bye > \"$4/bye\"; exit 0' TERM; while :; do sleep 0.1; done");
        Fake("1.0.0", "cd \"$4\"; echo 1.0.0 > previous; echo 1.0.1 > trying; echo 1.0.1 > current; exit 75");

        using Process starter = Starter(trialSeconds: 20);
        await TestAgent.UntilAsync(() => Task.FromResult(Text("current") == "1.0.1" && !File.Exists(Path.Combine(_root, "trying"))), "the new one runs");
        await Task.Delay(1500, Token);
        await StopAsync(starter);
        File.Exists(Path.Combine(_root, "bye")).Should().BeTrue("the agent was asked to stop, not cut off");
        File.Exists(Path.Combine(_root, "failed")).Should().BeFalse();
    }

    public void Dispose()
    {
        _releases.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Task<TestAgent> StartAsync() => TestAgent.StartAsync(Path.Combine(_root, "data"), change: options => options with
    {
        InstallFolder = _root,
        LatestRelease = _releases.Address + "latest.json",
        ReleaseFiles = _releases.Address + "v{0}/{1}",
    });

    private static async Task<UpdateView> CheckAsync(TestAgent agent)
    {
        await TestAgent.UntilAsync(async () => (await agent.GetAsync<UpdateView>("/update")) is { State: UpdateState.Idle, CheckedUtc: not null }
            or { State: UpdateState.Idle, Holdup: not null }, "the first check is over");
        (await agent.PostAsync("/update/check")).EnsureSuccessStatusCode();
        return await agent.GetAsync<UpdateView>("/update");
    }

    private static async Task<UpdateView> UpdateAsync(TestAgent agent)
    {
        await CheckAsync(agent);
        await agent.PostAsync("/update");
        UpdateView update = null!;
        await TestAgent.UntilAsync(async () => (update = await agent.GetAsync<UpdateView>("/update")).State == UpdateState.Idle, "it gives up");
        return update;
    }

    private void Install(string version)
    {
        Directory.CreateDirectory(Path.Combine(_root, "versions", version));
        File.WriteAllText(Path.Combine(_root, "current"), version);
    }

    private void Fake(string version, string body)
    {
        Install(version);
        string program = Path.Combine(_root, "versions", version, "modelr-agent");
        File.WriteAllText(program, "#!/bin/bash\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(program, (UnixFileMode)0b111_101_101);
    }

    private string Text(string name) => File.ReadAllText(Path.Combine(_root, name)).Trim();

    private Process Starter(int trialSeconds)
    {
        string script = Path.Combine(_root, "start.sh");
        File.Copy(Path.Combine(RepositoryRoot(), "Deploy", "start.sh"), script);
        return Process.Start(new ProcessStartInfo("/bin/bash", [script]) { Environment = { ["MODELR_TRIAL_SECONDS"] = $"{trialSeconds}" } })!;
    }

    private static async Task StopAsync(Process starter)
    {
        using Process kill = Process.Start("kill", ["-TERM", $"{starter.Id}"]);
        try
        {
            await starter.WaitForExitAsync(Token).WaitAsync(TimeSpan.FromSeconds(10), Token);
        }
        finally
        {
            if (!starter.HasExited)
                starter.Kill(entireProcessTree: true);
        }
    }

    private static string RepositoryRoot()
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Modelr.slnx")))
            folder = Path.GetDirectoryName(folder)!;
        return folder;
    }

    private sealed class FakeReleases : IDisposable
    {
        private readonly HttpListener _listener = new();

        public FakeReleases()
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Address = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
            probe.Stop();
            _listener.Prefixes.Add(Address);
            _listener.Start();
            _ = AnswerAsync();
        }

        public string Address { get; }

        /// <summary>The newest version, or null for a server that is having trouble.</summary>
        public string? Latest { get; set; } = AgentHost.Version;

        public byte[] Package { get; set; } = [];

        public string Checksum { get; set; } = "";

        public void Offer(string version, string program)
        {
            using var packed = new MemoryStream();
            using (var zip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            using (var tar = new TarWriter(zip))
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "modelr-agent")
                {
                    Mode = (UnixFileMode)0b111_101_101,
                    DataStream = new MemoryStream(Encoding.ASCII.GetBytes(program)),
                });
            }
            (Latest, Package) = (version, packed.ToArray());
            Checksum = Convert.ToHexStringLower(SHA256.HashData(Package));
        }

        public void Dispose() => _listener.Close();

        private async Task AnswerAsync()
        {
            while (true)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                {
                    return; // closed
                }
                string path = context.Request.Url!.AbsolutePath;
                byte[] body = path.EndsWith(".json", StringComparison.Ordinal) ? Encoding.UTF8.GetBytes($$"""{"tag_name":"v{{Latest}}"}""")
                    : path.EndsWith(".sha256", StringComparison.Ordinal) ? Encoding.UTF8.GetBytes(Checksum + "  file\n")
                    : Package;
                context.Response.StatusCode = Latest is null ? 500 : 200;
                context.Response.OutputStream.Write(body);
                context.Response.Close();
            }
        }
    }
}
