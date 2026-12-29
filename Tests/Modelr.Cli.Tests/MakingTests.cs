using System.Net.Sockets;
using Modelr.Cli.Commands;
using Modelr.Client;
using Modelr.Core.Api;
using Modelr.Core.Connection;
using Modelr.Core.Modules;
using Modelr.TestSupport;
using Spectre.Console;

namespace Modelr.Cli.Tests;

/// <summary>The commands there are where the app is, against the real agent on this computer.</summary>
public sealed class MakingTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private LocalAgent _agent = null!;
    private Workplace _place = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Out => Path.Combine(_folder, "out");

    public async ValueTask InitializeAsync()
    {
        _agent = await LocalAgent.StartAsync();
        _place = new Workplace(new AppPaths(_folder), "modelr-cli");
        Directory.CreateDirectory(Out);
    }

    public async ValueTask DisposeAsync()
    {
        _place.Dispose();
        await _agent.DisposeAsync();
        await TestFolder.DeleteAsync(_folder);
    }

    [Fact]
    public async Task ItMakesSomethingAndSavesItWhereTheAppFindsItToo()
    {
        await File.WriteAllBytesAsync(Path.Combine(_folder, "Red Fox.png"), [1, 2, 3], Token);
        (int code, string said) = await RunAsync("make", "fake", "a fox", "--prompt=--odd", "--picture", Path.Combine(_folder, "Red Fox.png"), "--save-to", Out);

        code.Should().Be(0, said);
        said.Should().Contain("Queued 2.").And.Contain("Saved     " + Out);
        Directory.GetFiles(Out).Should().HaveCount(2);
        // What the app would show: the same results, already here, and its form as it was left.
        var app = new Workplace(new AppPaths(_folder), "app");
        using AgentClient client = _agent.Client();
        app.Keeper.List(ResultKeeper.From(await client.FilesAsync(Token))).Should().HaveCount(2);
        app.Making.RememberedFolder("fake").Should().BeEmpty();
        app.Dispose();
        (await RunAsync("results")).Said.Should().Contain(Out);
        (await RunAsync("save")).Said.Should().Contain("already here");
    }

    /// <summary>A script finds the files beside it by where they are, so that has to be the same on the Mac.</summary>
    [Fact]
    public async Task FoldersAreZippedOnTheWayAndKeepTheirPlaces()
    {
        string game = Path.Combine(_folder, "game");
        foreach (string file in new[] { "art/models/build.py", "art/models/__pycache__/kit.pyc", "Assets/People.fbx", "Assets/Huge.psd", ".git/config" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(game, file))!);
            await File.WriteAllTextAsync(Path.Combine(game, file), "x", Token);
        }
        Directory.CreateDirectory(Path.Combine(game, "art", "empty"));
        (int code, string said) = await RunAsync("make", "fake", "x", "--do", "list", "--name", "some", "--save-to", Out,
            "--folder", Path.Combine(game, "art"), "--folder", Path.Combine(game, "Assets", "People.fbx"));
        code.Should().Be(0, said);
        said.Should().Contain("Sending art.zip");
        (await File.ReadAllLinesAsync(Path.Combine(Out, "some.txt"), Token)).Should().Equal("art/", "art/empty/", "art/models/", "art/models/build.py", "Assets/People.fbx");

        (code, said) = await RunAsync("make", "fake", "x", "--folder", Path.Combine(game, "art"), "--folder", Path.Combine(game, "gone"));
        code.Should().Be(1);
        said.Should().Contain("--folder: There is no file or folder");
    }

    /// <summary>Without it, only the app could show why a job failed, and an agent has no app.</summary>
    [Fact]
    public async Task AJobsOutputCanBeReadAfterwards()
    {
        (await RunAsync("make", "fake", "x", "--do", "fail", "--save-to", Out)).Code.Should().Be(1);
        using AgentClient client = _agent.Client();
        string job = (await client.JobsAsync(Token)).Finished[0].Job.Id;
        (int code, string said) = await RunAsync("output", job[^6..]);
        code.Should().Be(0, said);
        said.Trim().Should().Be(string.Join('\n', (await client.JobAsync(job, Token)).Lines).ReplaceLineEndings("\n").Trim()).And.NotBeEmpty();
        (code, said) = await RunAsync("output", "nothing");
        code.Should().Be(1);
        said.Should().Contain("No job ends in 'nothing'.");
    }

    [Fact]
    public async Task ATerminalSeesItAsItGoesAndEveryResultStays()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var text = new StringWriter();
        // The second only shows how far it is, and would go on for minutes.
        Task<int> command = CommandLine.RunAsync(["make", "fake", "a fox", "--do", "progress", "--times", "2", "--save-to", Out],
            Terminal(text), Around(), stop.Token);
        await UntilAsync(() => Plain(text).Contains("Making    [") && Plain(text).Contains("Waiting   1 job"), command);
        await stop.CancelAsync();
        (await command).Should().Be(130);

        using AgentClient client = _agent.Client();
        JobsView jobs = await client.JobsAsync(Token);
        foreach (JobView job in jobs.Queued.Append(jobs.Running!))
            await client.CancelAsync(job.Job.Id, Token);
        text = new StringWriter();
        (await CommandLine.RunAsync(["make", "fake", "a fox", "--times", "3", "--save-to", Out],
            Terminal(text), Around(), Token)).Should().Be(0, text.ToString());
        string left = Plain(text);
        Directory.GetFiles(Out).Should().HaveCount(3).And.OnlyContain(f => left.Contains(Path.GetFileName(f)));
    }

    [Fact]
    public async Task AFailureSaysWhyAndEndsWithAnError()
    {
        (int code, string said) = await RunAsync("make", "fake", "x", "--do", "fail", "--save-to", Out);
        code.Should().Be(1);
        said.Should().Contain("Failed    fake: x.").And.Contain("The fake tool failed (3)");
        (await RunAsync("make", "fake", "x", "--count", "9")).Should().Be((1, "Some of the values need attention.\n  --count: This should be 5 or less."));
        (await RunAsync("make", "fake", "x", "--ai-model", "detailed")).Said.Should().Contain("modelr setup fake --ai-model detailed");
    }

    [Fact]
    public async Task StoppingTheCommandLeavesTheJobOnTheMac()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var text = new StringWriter();
        Task<int> command = CommandLine.RunAsync(["make", "fake", "x", "--do", "sleep", "--save-to", Out], CommandLine.Screen(new LockedWriter(text), isTerminal: false), Around(), stop.Token);
        using AgentClient client = _agent.Client();
        JobView? running;
        while ((running = (await client.JobsAsync(Token)).Running) is null)
            await Task.Delay(20, Token);
        await UntilAsync(() => Plain(text).Contains("Queued."), command);
        await stop.CancelAsync();
        (await command).Should().Be(130);
        text.ToString().Should().Contain("It goes on on the Mac.");
        (await client.JobsAsync(Token)).Running!.Job.Id.Should().Be(running.Job.Id);

        (await RunAsync("cancel", AgentReport.ShortId(running.Job))).Code.Should().Be(0);
        (await RunAsync("cancel", "zzz")).Code.Should().Be(1);
        (await RunAsync("pause")).Code.Should().Be(0);
        (await RunAsync("queue")).Said.Should().StartWith("Queue     paused");
        (await RunAsync("resume")).Code.Should().Be(0);
        (await RunAsync("queue")).Said.Should().StartWith("Queue     running");
    }

    [Fact]
    public async Task AModuleIsSetUpAndThenReady()
    {
        (await RunAsync("modules")).Said.Should().MatchRegex("needy +Needs setting up: needs setting up");
        (int code, string said) = await RunAsync("setup", "needy");
        code.Should().Be(0, said);
        (await RunAsync("modules")).Said.Should().MatchRegex("needy +Needs setting up: ready");
        (await RunAsync("setup", "needy")).Should().Be((0, "It is already set up."));
    }

    /// <summary>An input called the same as one of the command's own options could never be given.</summary>
    [Fact]
    public async Task EveryInputOfEveryModuleIsAnOptionWithHelp()
    {
        using AgentClient client = _agent.Client();
        List<ModuleView> all = [.. (await client.ModulesAsync(Token)).Where(m => m.Description is not null)];
        all.Count.Should().BeGreaterThan(8, "the real modules are here too");
        foreach (ModuleView module in all)
        {
            module.Description!.Inputs.Select(i => i.Id).Should().NotIntersectWith(MakeOptions.Shared, module.Id);
            (int code, string said) = await RunAsync("make", module.Id, "--help");
            code.Should().Be(0);
            foreach (InputDescription input in module.Description.Inputs)
                said.Should().Contain($"--{input.Id} <").And.Contain(input.Label);
        }
    }

    [Theory]
    [InlineData("There is no module called nope", "make", "nope")]
    [InlineData("Put quotes around the whole prompt", "make", "fake", "a", "fox")]
    [InlineData("fake has no --promt. It has: --prompt,", "make", "fake", "--promt", "x")]
    [InlineData("--name needs something after it", "make", "fake", "x", "--name", "--count", "2")]
    [InlineData("--name is there twice", "make", "fake", "x", "--name", "a", "--name", "b")]
    [InlineData("It has: quick, detailed", "make", "fake", "x", "--ai-model", "best")]
    [InlineData("The port should be", "make", "fake", "x", "--port", "many")]
    [InlineData("missing required argument", "make")]
    public async Task SomethingMistypedQueuesNothingAndSaysWhatWouldBeRight(string expected, params string[] typed)
    {
        (int code, string said) = await RunAsync(typed);
        code.Should().Be(2, said);
        said.Should().Contain(expected);
        using AgentClient client = _agent.Client();
        JobsView jobs = await client.JobsAsync(Token);
        (jobs.Running, jobs.Queued.Count, jobs.Finished.Count).Should().Be((null, 0, 0));
    }

    [Fact]
    public async Task WithoutAConnectionItSaysWhatToDo()
    {
        _place.Preferences.Change(s => s with { Connection = new ConnectionSettings() });
        (int code, string said) = await RunAsync(new OnThePc(_place, (_, _) => throw new InvalidOperationException()), "queue");
        (code, said).Should().Be((1, "The connection to the Mac isn't set up yet. Do that in the Modelr app, under Settings."));

        var closed = new DirectTunnel(LocalSite.FreePort());
        closed.Break("The Mac refused the key.");
        (await RunAsync(Around(closed), "queue")).Should().Be((1, "The Mac refused the key."));
        (await RunAsync(new OnTheMac(), "help")).Said.Should().NotContain("make");
    }

    [Fact]
    public async Task OnABusyMacAJobIsStillQueuedOnce()
    {
        Around();
        int opened = 0;
        var busy = new OnThePc(_place, (_, _) =>
        {
            var tunnel = new DirectTunnel(++opened == 1 ? LocalSite.FreePort() : _agent.Port);
            if (opened == 1)
                tunnel.Break(SshText.Busy);
            return tunnel;
        });
        (int code, string said) = await RunAsync(busy, "make", "fake", "a fox", "--save-to", Out);
        code.Should().Be(0, said);
        said.Should().StartWith("The Mac is busy, still trying...\nQueued.");
        (await QueuedAsync()).Should().Be(1);
    }

    /// <summary>The one moment nobody can know whether it was queued, so it must not be sent again.</summary>
    [Fact]
    public async Task WhenOnlyTheAnswerIsLostItIsNotQueuedAgain()
    {
        using var way = new TcpListener(System.Net.IPAddress.Loopback, 0);
        way.Start();
        Task passing = PassAsync(way);
        (int code, string said) = await RunAsync(Around(new DirectTunnel(((System.Net.IPEndPoint)way.LocalEndpoint).Port)), "make", "fake", "a fox", "--save-to", Out);
        code.Should().Be(1);
        said.Should().Contain("may be queued or not").And.NotContain("Nothing was queued");
        (await QueuedAsync()).Should().Be(1);
        way.Stop();
        await passing;

        // Everything goes through, except the answer to queuing something.
        async Task PassAsync(TcpListener listener)
        {
            try
            {
                while (true)
                    _ = OneAsync(await listener.AcceptTcpClientAsync(Token));
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException or OperationCanceledException)
            {
                // The test is over.
            }
        }

        async Task OneAsync(TcpClient from)
        {
            using TcpClient pc = from, mac = new();
            await mac.ConnectAsync(System.Net.IPAddress.Loopback, _agent.Port, Token);
            bool queuing = false;
            await Task.WhenAny(CopyAsync(pc, mac, asked => queuing |= asked.StartsWith("POST /jobs ", StringComparison.Ordinal)),
                CopyAsync(mac, pc, _ => { }));

            async Task CopyAsync(TcpClient one, TcpClient other, Action<string> look)
            {
                byte[] bytes = new byte[65536];
                int read;
                while ((read = await one.GetStream().ReadAsync(bytes, Token)) > 0)
                {
                    look(System.Text.Encoding.Latin1.GetString(bytes, 0, read));
                    if (queuing && one == mac)
                        return;
                    await other.GetStream().WriteAsync(bytes.AsMemory(0, read), Token);
                }
            }
        }
    }

    private async Task<int> QueuedAsync()
    {
        using AgentClient client = _agent.Client();
        JobsView jobs = await client.JobsAsync(Token);
        return jobs.Going.Count() + jobs.Finished.Count;
    }

    /// <summary>Waits for something to show, and fails at once if the command ends without it.</summary>
    private static async Task UntilAsync(Func<bool> shown, Task<int> command)
    {
        var time = System.Diagnostics.Stopwatch.StartNew();
        while (!shown())
        {
            time.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30));
            command.IsCompleted.Should().BeFalse("it is still being followed");
            await Task.Delay(20, Token);
        }
    }

    private static string Plain(StringWriter text)
    {
        string all;
        lock (text)
            all = text.ToString();
        return System.Text.RegularExpressions.Regex.Replace(all, "\u001b\\[[0-9;?]*[A-Za-z]", "");
    }

    private Task<(int Code, string Said)> RunAsync(params string[] typed) => RunAsync(Around(), typed);

    private static async Task<(int Code, string Said)> RunAsync(Surroundings around, params string[] typed)
    {
        var text = new StringWriter();
        int code = await CommandLine.RunAsync(typed, CommandLine.Screen(text, isTerminal: false), around, Token);
        return (code, text.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    private OnThePc Around(ITunnel? tunnel = null)
    {
        _place.Preferences.Change(s => s with
        {
            Connection = new ConnectionSettings { Address = "mac.test", User = "someone", Alias = "mac", SshProgram = @"C:\ssh.exe", SshConfig = @"C:\config" },
        });
        return new OnThePc(_place, (_, _) => tunnel ?? new DirectTunnel(_agent.Port));
    }

    /// <summary>Spectre.Console takes only the real screen for a terminal, so this says it is one.</summary>
    private static IAnsiConsole Terminal(StringWriter text) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Ansi = AnsiSupport.Yes,
        ColorSystem = ColorSystemSupport.Standard,
        Interactive = InteractionSupport.Yes,
        Out = new TerminalOutput(new LockedWriter(text)),
        Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
    });

    private sealed class TerminalOutput(TextWriter writer) : IAnsiConsoleOutput
    {
        public TextWriter Writer => writer;

        public bool IsTerminal => true;

        public int Width => 300;

        public int Height => 30;

        public void SetEncoding(System.Text.Encoding encoding)
        {
        }
    }

    /// <summary>Lets a test read what a command is still writing.</summary>
    private sealed class LockedWriter(StringWriter inner) : StringWriter
    {
        public override void Write(char value)
        {
            lock (inner)
                inner.Write(value);
        }

        public override void Write(string? value)
        {
            lock (inner)
                inner.Write(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            lock (inner)
                inner.Write(buffer, index, count);
        }
    }
}
