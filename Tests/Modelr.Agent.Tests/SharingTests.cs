using Modelr.Agent.Jobs;
using Modelr.Agent.Mac;
using Modelr.Agent.Programs;
using Modelr.Agent.Storage;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Health;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;

namespace Modelr.Agent.Tests;

/// <summary>Which jobs run side by side, and what is known of them.</summary>
public sealed class SharingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TwoLongOnesAndAShortOneRunTogetherAndTheRestWait()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        await QueueAsync(agent, "long a", "long b", "long c", "short d", "short e");
        await RunningAsync(agent, "a", "b", "d");
        await StaysAsync(agent, "a", "b", "d");
        (await agent.GetAsync<StatusView>("/status")).Queue.AlsoRunning.Should().HaveCount(2);

        await EndAsync(agent, "d");
        await RunningAsync(agent, "a", "b", "e");
        await EndAsync(agent, "a");
        await RunningAsync(agent, "b", "c", "e");
        foreach (string left in new[] { "b", "c", "e" })
            await EndAsync(agent, left);
        await RunningAsync(agent);
        (await agent.GetAsync<JobsView>("/jobs")).Finished.Should().HaveCount(5).And.OnlyContain(j => j.Job.State == JobState.Succeeded);
    }

    /// <summary>The ones that need the Mac to themselves would wait forever if long ones could keep going past them.</summary>
    [Fact]
    public async Task OneThatRunsAloneIsNotPassedByLongOnesAndHasTheMacToItself()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        await QueueAsync(agent, "long a");
        string alone = await agent.QueueFakeAsync("sleep", "alone");
        await QueueAsync(agent, "long b", "short c");
        await RunningAsync(agent, "a", "c");
        await StaysAsync(agent, "a", "c");

        await EndAsync(agent, "a");
        await EndAsync(agent, "c");
        await RunningAsync(agent, "alone");
        await StaysAsync(agent, "alone");
        await agent.PostAsync($"/jobs/{alone}/cancel");
        await RunningAsync(agent, "b");
    }

    [Fact]
    public async Task WithTooLittleFreeMemoryItWaitsAndSaysSo()
    {
        await using TestAgent agent = await TestAgent.StartAsync(machine: new FakeMachine { MemoryTotal = 16L << 30 });
        await QueueAsync(agent, "long a", "short b");
        await TestAgent.UntilAsync(async () => (await agent.GetAsync<StatusView>("/status")).Queue.Reason
            == "There isn't enough free memory yet to run short beside long.", "it says why");
        agent.Machine.MemoryTotal = 64L << 30;
        await RunningAsync(agent, "a", "b");
        (await agent.GetAsync<StatusView>("/status")).Queue.Reason.Should().BeNull();
    }

    [Fact]
    public async Task EachKnowsWhatItHasToMakeRoomFor()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string first = (await QueueAsync(agent, "long a"))[0];
        await agent.LineAsync(first, "neighbor no, ahead no");
        string second = (await QueueAsync(agent, "long b"))[0];
        await agent.LineAsync(second, "neighbor no, ahead yes");
        await QueueAsync(agent, "short c");
        await agent.LineAsync(first, "neighbor yes, ahead no");
        await agent.LineAsync(second, "neighbor yes, ahead yes");
        await EndAsync(agent, "a");
        await agent.LineAsync(second, "neighbor yes, ahead no");
    }

    /// <summary>Hours can be in the long one, and the short one may be all it takes to cool down.</summary>
    [Fact]
    public async Task HeatStopsTheShortOneFirstAndTheLongOneOnlyIfItGetsHotterStill()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        IReadOnlyList<string> jobs = await QueueAsync(agent, "long a", "short b", "short c");
        await RunningAsync(agent, "a", "b");
        agent.Machine.Heat = 2;
        (await agent.FinishedAsync(jobs[1])).Job.Message.Should().Be("The Mac got too hot (level 2). The job was stopped.");
        await StaysAsync(agent, "a"); // still as hot, but it has time to cool down, and nothing new starts
        (await agent.GetAsync<StatusView>("/status")).Queue.Paused.Should().BeTrue();

        agent.Machine.Heat = 3;
        (await agent.FinishedAsync(jobs[0])).Job.State.Should().Be(JobState.Failed);
    }

    [Fact]
    public async Task IfItDoesntCoolDownInTimeTheLongOneIsStoppedToo()
    {
        await using TestAgent agent = await TestAgent.StartAsync(change: o => o with { CoolingTime = TimeSpan.FromMilliseconds(300) });
        IReadOnlyList<string> jobs = await QueueAsync(agent, "long a", "short b");
        await RunningAsync(agent, "a", "b");
        agent.Machine.Heat = 2;
        (await agent.FinishedAsync(jobs[0])).Job.State.Should().Be(JobState.Failed);
    }

    [Fact]
    public async Task StoppingTheAgentInterruptsThemAll()
    {
        string folder = TestAgent.NewFolder();
        await using (TestAgent agent = await TestAgent.StartAsync(folder))
        {
            await QueueAsync(agent, "long a", "long b", "short c");
            await RunningAsync(agent, "a", "b", "c");
        }
        await using (TestAgent again = await TestAgent.StartAsync(folder))
            (await again.GetAsync<JobsView>("/jobs")).Finished.Should().HaveCount(3).And.OnlyContain(j => j.Job.State == JobState.Interrupted);
        await TestSupport.TestFolder.DeleteAsync(folder);
    }

    /// <summary>Kept with the job, so it can be looked at the day after.</summary>
    [Fact]
    public async Task WhatAJobUsedIsKeptWithIt()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string job = (await QueueAsync(agent, "long a"))[0];
        await TestAgent.UntilAsync(async () => (await agent.JobAsync(job)).Job.Use is { MostMemoryBytes: not null, Alone.Seconds: > 0 }, "it is measured");
        await EndAsync(agent, "a");
        JobUse use = (await agent.FinishedAsync(job)).Job.Use!;
        (use.MostMemoryBytes, use.Processors, use.Shared).Should().Be((10L << 30, null, null), "what can't be read isn't 0");
        use.Alone!.Done.Should().BePositive();
    }

    [Fact]
    public void OnlyItsOwnProgramsCountAndWhatThoseStarted()
    {
        var time = new Clock();
        var meter = new JobMeter(time);
        meter.Started(10);
        time.Seconds = 2;
        meter.Look([Spent(10, 1, 1), Spent(11, 10, 3), Spent(99, 1, 50)], new HealthReading(default) { GpuPercent = 80, MemoryUsedBytes = 5 });
        meter.Processors.Should().Be(2, "4 seconds of work in 2");
        time.Seconds = 4;
        // One has ended, another is new. Neither makes it look less busy than it was.
        meter.Look([Spent(10, 1, 2), Spent(12, 10, 5), Spent(99, 1, 60)], new HealthReading(default) { GpuPercent = 40, MemoryUsedBytes = 3 });
        meter.Processors.Should().Be(3);
        JobUse use = meter.Use();
        (use.Processors, use.MostProcessors, use.GraphicsPercent, use.MostMemoryBytes).Should().Be((2.5, 3, 60, 5L));
    }

    [Fact]
    public void WhatSharingCostIsFoundFromHowFastItGotOn()
    {
        var time = new Clock();
        var meter = new JobMeter(time);
        void Go(int seconds, double each, bool? shared, int changes)
        {
            for (int i = 0; i < seconds; i++)
            {
                time.Seconds++;
                meter.Did(each, shared, changes);
            }
        }
        time.Seconds = 500; // getting ready isn't timed
        Go(101, 0.1, false, 1);
        meter.Use().SlowerPercent.Should().BeNull("there is nothing to compare with");
        Go(31, 0.08, true, 2);
        meter.Use().SlowerPercent.Should().BeNull("half a minute says little");
        Go(200, 0.001, null, 3); // behind another, on purpose
        Go(71, 0.08, true, 4);
        JobUse use = meter.Use();
        use.Alone!.Seconds.Should().Be(100);
        use.Shared!.Seconds.Should().Be(100);
        use.SlowerPercent.Should().BeApproximately(20, 0.001);
        JobText.Sharing(new Job("x", JobKind.Run, "playtest", new Dictionary<string, string>(), default) { Use = use }).Should().Be("20% slower while sharing the Mac");
    }

    /// <summary>On the real Mac, games that waited for a processor looked idle. So the second playtest started more, until none was free.</summary>
    [Fact]
    public void GamesThatWaitForAProcessorStillNeedOneEach()
    {
        var time = new Clock();
        var meter = new JobMeter(time);
        for (int game = 1; game <= 8; game++)
            meter.Started(game);
        time.Seconds = 10;
        meter.Look([.. Enumerable.Range(1, 8).Select(game => Spent(game, 100, 6))], new HealthReading(default));
        meter.Needs.Should().BeNull("it is still getting ready");
        meter.Did(1, null, 0);
        meter.Processors.Should().BeApproximately(4.8, 0.001);
        meter.Needs.Should().Be(8);
        for (int game = 1; game <= 6; game++)
            meter.Ended(game);
        time.Seconds = 20;
        meter.Look([Spent(7, 100, 16), Spent(8, 100, 16)], new HealthReading(default));
        meter.Needs.Should().Be(2, "its last ones leave room");
    }

    [Fact]
    public async Task TwoThatFinishAtOnceNeverGetTheSameFile()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        IReadOnlyList<string> jobs = await QueueAsync(agent, "long same", "long same");
        await RunningAsync(agent, "same", "same");
        await EndAsync(agent, "same");
        string[] made = [.. (await agent.FinishedAsync(jobs[0])).Results.Concat((await agent.FinishedAsync(jobs[1])).Results).Select(r => r.Name)];
        made.Should().BeEquivalentTo("same.txt", "same-2.txt");

        AgentFolders folders = agent.Host.Folders;
        string first = folders.NewOutput("fox", "png", "job 1");
        folders.NewOutput("fox", "png", "job 2").Should().NotBe(first, "the first may not have written its yet");
        folders.Release("job 1");
        folders.NewOutput("fox", "png", "job 3").Should().Be(first, "it never made it");
    }

    /// <summary>On a Mac another program starts it, which has to be gone by then: its number is what is measured and stopped.</summary>
    [Fact]
    public async Task AProgramThatGivesWayIsStillTheOneStarted()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a Mac has it, and this needs a shell.");
        int id = 0;
        List<string> said = [];
        var programs = new ProgramRunner(new DiagLog(new MemorySink(), new LogRedactor()));
        int exit = await programs.RunAsync(new ProgramStart("/bin/sh", ["-c", "echo $$ \"$1\"; exit 7", "sh", "a  'b'"]) { GivesWay = true },
            said.Add, Token, started => id = started);
        exit.Should().Be(7);
        said.Should().Equal($"{id} a  'b'");
    }

    /// <summary>The real ps, wherever there is one.</summary>
    [Fact]
    public async Task TheProgramsReallyRunningAreRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The agent only runs on Windows to be tried out.");
        (await new Machine().ReadProgramsAsync(Token)).Should().Contain(p => p.Id == Environment.ProcessId && p.Processor > TimeSpan.Zero);
    }

    private static ProgramTime Spent(int id, int parent, double seconds) => new(id, parent, TimeSpan.FromSeconds(seconds));

    private static async Task<IReadOnlyList<string>> QueueAsync(TestAgent agent, params string[] jobs)
    {
        List<string> ids = [];
        foreach (string[] job in jobs.Select(j => j.Split(' ')))
            ids.Add((await agent.QueueAsync(new NewJob(job[0]) { Values = new Dictionary<string, string> { ["prompt"] = job[1] } })).Single().Job.Id);
        return ids;
    }

    private static Task EndAsync(TestAgent agent, string name)
    {
        Directory.CreateDirectory(agent.Host.Folders.Tools);
        return File.WriteAllTextAsync(Path.Combine(agent.Host.Folders.Tools, name + ".end"), "", Token);
    }

    private static async Task<string[]> NowAsync(TestAgent agent) =>
        [.. (await agent.GetAsync<JobsView>("/jobs")).AllRunning.Select(j => j.Job.Values["prompt"]).Order(StringComparer.Ordinal)];

    private static Task RunningAsync(TestAgent agent, params string[] names) =>
        TestAgent.UntilAsync(async () => (await NowAsync(agent)).SequenceEqual(names), $"'{string.Join(", ", names)}' run");

    /// <summary>The agent looks again every 50 ms here, so anything it would start has started by the end.</summary>
    private static async Task StaysAsync(TestAgent agent, params string[] names)
    {
        for (int i = 0; i < 10; i++)
        {
            await Task.Delay(50, Token);
            (await NowAsync(agent)).Should().Equal(names);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; }

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Seconds;
    }
}
