using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Modelr.Agent;
using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Golden;

/// <summary>
/// What the Mac's commands print, ask for and end with. The real program is started, as Deploy/modelr does, and talks to a
/// stand-in for the agent that answers from a script, so nothing here depends on how the program is built inside.
/// </summary>
public sealed class MacCommandTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static readonly UpdateView UpToDate = new("1.0.0", UpdateState.Idle) { Latest = "1.0.0", CheckedUtc = Now.AddMinutes(-150) };

    private static readonly UpdateView Newer = UpToDate with { Latest = "1.1.0", Available = true };

    private static readonly QueueView Idle = new(false, null, null);

    private static readonly JobsView NoJobs = new(null, [], []);

    [Fact]
    public async Task CommandsThatOnlyLook()
    {
        JobView running = View("image", JobState.Running, 40), waiting = View("sound", JobState.Queued);
        JobView failed = View("video", JobState.Failed) with { Job = View("video", JobState.Failed).Job with { Message = "It ran out of memory." } };
        HealthReading reading = new(Now)
        {
            Heat = 1, CpuPercent = 42, GpuPercent = 97.4, MemoryUsedBytes = 41L << 30, MemoryTotalBytes = 64L << 30,
            MemoryPressure = MemoryPressure.Warning, SwapUsedBytes = 2L << 30, DiskFreeBytes = 300L << 30, DiskTotalBytes = 926L << 30, Job = "image",
        };
        await CheckAsync(nameof(CommandsThatOnlyLook),
            new("the version", "version", []),
            new("help", "help", []),
            new("a command it doesn't know", "dance", []) { Alone = true }, // the answer repeats what was typed
            new("status, with nothing going on", "status", [("/status", Status(UpToDate, Idle)), ("/jobs", NoJobs)]),
            new("status, never checked for updates", "status", [("/status", Status(new("1.0.0", UpdateState.Idle), Idle)), ("/jobs", NoJobs)]),
            new("status, with jobs and an update held up", "status",
            [
                ("/status", Status(Newer with { State = UpdateState.WaitingForJob, Holdup = "A job is running." }, new(false, null, running.Job.Id))),
                ("/jobs", new JobsView(running, [waiting, waiting], [failed])),
            ]),
            new("status, paused, and a job that doesn't say how far it is", "status",
            [
                ("/status", Status(UpToDate, new(true, "You paused it.", null))), ("/jobs", new JobsView(running with { Percent = null }, [waiting], [])),
            ]),
            new("status, when the agent has a problem", "status", [("/status", 500)]),
            new("health, into a file", "health", [("/status", Status(UpToDate, Idle)), ("/health", new[] { reading })]),
            new("health, when little can be read", "health", [("/status", Status(UpToDate, Idle)), ("/health", new[] { new HealthReading(Now) })]),
            new("check, and there is a newer one", "check", [("/update/check", Newer)]),
            new("check, and it couldn't", "check", [("/update/check", UpToDate with { Holdup = "GitHub couldn't be reached." })]));
    }

    [Fact]
    public Task CommandsWhenTheAgentIsntRunning() => CheckAsync(nameof(CommandsWhenTheAgentIsntRunning),
        [.. new[] { "status", "health", "check", "update" }.Select(command => new Scene(command, command, []) { NothingThere = true })]);

    [Fact]
    public Task Updating()
    {
        UpdateView done = new("1.1.0", UpdateState.Idle) { Latest = "1.1.0", CheckedUtc = Now };
        return CheckAsync(nameof(Updating),
            new("already up to date", "update", [("/update", UpToDate)]),
            new("it goes in, after a job, through a restart", "update",
            [
                ("/update", Newer with { State = UpdateState.Checking }),
                ("/update", Newer with { State = UpdateState.Downloading }),
                ("/update", Newer with { State = UpdateState.Downloading }),
                ("/update", Newer with { State = UpdateState.WaitingForJob, Holdup = "A job is running." }),
                ("/update", Newer with { State = UpdateState.Restarting }),
                ("/update", 503),
                ("/update", done),
            ]),
            new("the new version doesn't last, and it goes back", "update",
            [
                ("/update", Newer with { State = UpdateState.Restarting }),
                ("/update", done),
                ("/update", 503),
                ("/update", Newer with { Holdup = "1.1.0 didn't start, so it went back." }),
            ]),
            new("the download fails", "update",
            [
                ("/update", Newer with { State = UpdateState.Downloading }),
                ("/update", Newer with { Holdup = "The download failed." }),
            ]));
    }

    [Fact]
    public Task StartingTheAgentWrongly() => CheckAsync(nameof(StartingTheAgentWrongly),
        new("an option it doesn't know", "--dance yes", []) { Alone = true },
        new("no data folder", "--port 5", []) { Alone = true });

    private static JobView View(string module, JobState state, int? percent = null) =>
        new(new Job(Guid.NewGuid().ToString("N"), JobKind.Run, module, new Dictionary<string, string>(), Now) { State = state }, percent, []);

    private static StatusView Status(UpdateView update, QueueView queue) => new(update, queue, 0, 1, 300L << 30, []);

    /// <param name="Answers">In order for each path, the last again from then on. A number is an error with that status.</param>
    private sealed record Scene(string Title, string Command, IReadOnlyList<(string Path, object Answer)> Answers)
    {
        /// <summary>Nothing is listening at all.</summary>
        public bool NothingThere { get; init; }

        /// <summary>Without the port Deploy/modelr adds.</summary>
        public bool Alone { get; init; }
    }

    private static async Task CheckAsync(string name, params Scene[] scenes)
    {
        // At once: most of an update is waiting.
        string[] texts = await Task.WhenAll(scenes.Select(PlayAsync));
        await Golden.CheckAsync(string.Join('\n', texts), name);
    }

    private static async Task<string> PlayAsync(Scene scene)
    {
        (HttpListener listener, int port) = Listen();
        List<string> asked = [];
        if (scene.NothingThere)
            listener.Close();
        else
            _ = AnswerAsync(listener, scene.Answers, asked);
        try
        {
            string[] args = [.. scene.Command.Split(' '), .. scene.Alone ? [] : new[] { "--port", port.ToString(CultureInfo.InvariantCulture) }];
            using var program = Process.Start(new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "modelr-agent.dll"), .. args])
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            })!;
            Task<string> output = program.StandardOutput.ReadToEndAsync(), errors = program.StandardError.ReadToEndAsync();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(90));
            try
            {
                await program.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                program.Kill(entireProcessTree: true);
                throw new TimeoutException($"modelr {scene.Command} didn't end ({scene.Title}).");
            }
            var text = new Transcript();
            text.Add(scene.Title, "$ modelr " + scene.Command, (await output).Replace(AgentHost.Version, "<version>", StringComparison.Ordinal).TrimEnd());
            if ((await errors).Trim() is { Length: > 0 } said)
                text.Add("errors", said);
            text.Add("ends with", program.ExitCode.ToString(CultureInfo.InvariantCulture));
            lock (asked)
                text.Add("asked the agent", asked);
            return text.ToString();
        }
        finally
        {
            listener.Close();
        }
    }

    private static async Task AnswerAsync(HttpListener listener, IReadOnlyList<(string Path, object Answer)> answers, List<string> asked)
    {
        Dictionary<string, Queue<object>> left = answers.GroupBy(a => a.Path).ToDictionary(g => g.Key, g => new Queue<object>(g.Select(a => a.Answer)));
        try
        {
            while (true)
            {
                HttpListenerContext context = await listener.GetContextAsync();
                string path = context.Request.RawUrl!;
                lock (asked)
                    asked.Add(context.Request.HttpMethod + " " + path);
                object answer = !left.TryGetValue(path, out Queue<object>? next) ? 404 : next.Count > 1 ? next.Dequeue() : next.Peek();
                if (answer is int status)
                {
                    context.Response.StatusCode = status;
                }
                else
                {
                    context.Response.ContentType = "application/json";
                    context.Response.OutputStream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(answer, answer.GetType(), ApiJson.Options)));
                }
                context.Response.Close();
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
        {
            // Closed.
        }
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
}
