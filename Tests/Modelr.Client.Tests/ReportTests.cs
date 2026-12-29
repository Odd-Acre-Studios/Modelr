using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Client.Tests;

/// <summary>What the commands and the app say about the agent, word for word, and following it through an update.</summary>
public sealed class ReportTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static readonly UpdateView UpToDate = new("1.0.0", UpdateState.Idle) { Latest = "1.0.0", CheckedUtc = Now.AddMinutes(-150) };

    private static readonly UpdateView Newer = UpToDate with { Latest = "1.1.0", Available = true };

    private static readonly UpdateView Updated = new("1.1.0", UpdateState.Idle) { Latest = "1.1.0", CheckedUtc = Now };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheStatusSaysWhatRunsWhatWaitsAndWhatHoldsAnUpdateUp()
    {
        JobView running = View("image", JobState.Running, 40), waiting = View("sound", JobState.Queued);
        JobView failed = View("video", JobState.Failed);
        failed = failed with { Job = failed.Job with { Message = "It ran out of memory." } };
        using var busy = new ScriptedAgent(
            ("GET /status", [Status(Newer with { State = UpdateState.WaitingForJob, Holdup = "A job is running." }, new(false, null, running.Job.Id))]),
            ("GET /jobs", [new JobsView(running, [waiting, waiting], [failed])]));
        Text(await AgentReport.StatusAsync(busy.Client, Token)).Should().Equal(
            "Version: 1.0.0", "Newest: 1.1.0, ready to install", "Checked: 2 h ago", "Update: 1.1.0 is downloaded and waiting",
            "Holdup: A job is running.", "Queue: running, 2 waiting", "Running: image, 40%", "Failed: video, last: It ran out of memory.");

        using var paused = new ScriptedAgent(
            ("GET /status", [Status(new("1.0.0", UpdateState.Idle), new(true, "You paused it.", null))]), ("GET /jobs", [new JobsView(null, [], [])]));
        Text(await AgentReport.StatusAsync(paused.Client, Token)).Should().Equal(
            "Version: 1.0.0", "Newest: not known yet", "Checked: never", "Queue: paused, 0 waiting. You paused it.");
    }

    [Fact]
    public async Task TheQueueShowsAllThatRunAndWhatSharingCost()
    {
        JobView first = View("playtest", JobState.Running, 40), second = View("image", JobState.Running);
        first = first with { Job = first.Job with { Use = new() { Alone = new(100, 100), Shared = new(90, 100) } } };
        var jobs = new JobsView(first, [], []) { AlsoRunning = [second] };
        using var agent = new ScriptedAgent(("GET /status", [Status(UpToDate, new(false, null, first.Job.Id) { AlsoRunning = [second.Job.Id] })]), ("GET /jobs", [jobs]));
        IReadOnlyList<string> lines = Text(await AgentReport.QueueLinesAsync(agent.Client, Token));
        lines.Should().HaveCount(3);
        lines[1].Should().EndWith("Running, 40%. 10% slower while sharing the Mac");
        lines[2].Should().Contain("image").And.EndWith("Running");
    }

    [Fact]
    public async Task AGaugeThatCantBeReadSaysSoAndNeverShowsZero()
    {
        var full = new HealthReading(Now)
        {
            Heat = 1, CpuPercent = 42, GpuPercent = 97.4, MemoryUsedBytes = 41L << 30, MemoryTotalBytes = 64L << 30, MemoryPressure = MemoryPressure.Warning,
            SwapUsedBytes = 2L << 30, DiskFreeBytes = 300L << 30, DiskTotalBytes = 926L << 30, Job = "image",
        };
        using var agent = new ScriptedAgent(("GET /status", [Status(UpToDate, new(false, null, null))]), ("GET /health", [new[] { full }, new[] { new HealthReading(Now) }]));
        Text(await AgentReport.HealthAsync(agent.Client, Token)).Should().Equal(
            "Heat: 1, TOO HOT (jobs stop at 1)", "Processor: 42%", "Graphics: 97%", "Memory: 41.0 GB of 64.0 GB used, running short",
            "Swap: 2.0 GB used", "Disk: 626.0 GB of 926.0 GB used", "Job: image");
        IReadOnlyList<string> nothing = Text(await AgentReport.HealthAsync(agent.Client, Token));
        nothing.SkipLast(1).Should().HaveCount(6).And.OnlyContain(line => line.EndsWith(": can't be read"));
        nothing[^1].Should().Be("Job: none");
    }

    [Fact]
    public async Task LookingForAnUpdateWorkedUnlessSomethingIsInTheWay()
    {
        using var agent = new ScriptedAgent(("POST /update/check", [Newer, UpToDate with { Holdup = "GitHub couldn't be reached." }]));
        (IReadOnlyList<ReportLine> lines, bool worked) = await AgentReport.CheckAsync(agent.Client, Token);
        (Text(lines)[1], worked).Should().Be(("Newest: 1.1.0, ready to install", true));
        (lines, worked) = await AgentReport.CheckAsync(agent.Client, Token);
        (Text(lines)[^1], worked).Should().Be(("Holdup: GitHub couldn't be reached.", false));
    }

    /// <summary>All at once, as most of an update is waiting for the new version to prove itself.</summary>
    [Fact]
    public async Task AnUpdateIsFollowedThroughItsRestartAndSaysHowItEnded()
    {
        await Task.WhenAll(
            UpdateAsync(true, ["Already up to date (1.0.0)."], UpToDate),
            UpdateAsync(true,
                ["checking for a newer version", "downloading 1.1.0", "1.1.0 is downloaded and waiting. A job is running.", "restarting into 1.1.0", "Updated from 1.0.0 to 1.1.0."],
                Newer with { State = UpdateState.Checking }, Newer with { State = UpdateState.Downloading }, Newer with { State = UpdateState.Downloading },
                Newer with { State = UpdateState.WaitingForJob, Holdup = "A job is running." }, Newer with { State = UpdateState.Restarting }, 503, Updated),
            UpdateAsync(false, ["restarting into 1.1.0", "Still on 1.0.0. 1.1.0 didn't start, so it went back."],
                Newer with { State = UpdateState.Restarting }, Updated, 503, Newer with { Holdup = "1.1.0 didn't start, so it went back." }),
            UpdateAsync(false, ["downloading 1.1.0", "Still on 1.0.0. The download failed."],
                Newer with { State = UpdateState.Downloading }, Newer with { Holdup = "The download failed." }));
    }

    private static async Task UpdateAsync(bool worked, string[] expected, params object[] answers)
    {
        using var agent = new ScriptedAgent(("POST /update", [answers[0]]), ("GET /update", answers.Length > 1 ? answers[1..] : answers));
        List<string> said = [];
        bool updated = await AgentUpdate.RunAsync(agent.Client, said.Add, Token);
        said.Should().Equal(expected);
        updated.Should().Be(worked);
    }

    private static string[] Text(IReadOnlyList<ReportLine> lines) => [.. lines.Select(l => $"{l.Name}: {l.Text}")];

    private static JobView View(string module, JobState state, int? percent = null) =>
        new(new Job(Guid.NewGuid().ToString("N"), JobKind.Run, module, new Dictionary<string, string>(), Now) { State = state }, percent, []);

    private static StatusView Status(UpdateView update, QueueView queue) => new(update, queue, 0, 1, 300L << 30, []);
}
