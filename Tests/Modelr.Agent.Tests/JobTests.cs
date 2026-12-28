using System.Diagnostics;
using System.Globalization;
using System.Net;
using Modelr.Agent.Programs;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;

namespace Modelr.Agent.Tests;

/// <summary>Jobs through the real agent and real programs: what they make, and how they go wrong.</summary>
public sealed class JobTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What a shell, a command line or a wrong encoding would change.</summary>
    public static TheoryData<string> OddPrompts =>
    [
        "a \"quoted\" fox's tail",
        "$HOME `whoami` $(echo no) %PATH% !x! ^&|<>;*?",
        "first line\nsecond line\r\nthird\ttabbed",
        "ends with a backslash\\",
        "\\\"",
        "--help",
        "a fox \U0001F98A caf\u00E9 \u65E5\u672C",
    ];

    [Theory]
    [MemberData(nameof(OddPrompts))]
    public async Task APromptReachesTheProgramExactly(string prompt)
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await agent.RunFakeAsync(prompt: prompt);

        job.Job.State.Should().Be(JobState.Succeeded, job.Job.Message);
        (await agent.Http.GetStringAsync("/files/" + job.Results.Single().Id, Token)).Should().Be(prompt);
    }

    [Fact]
    public async Task AJobMakesSeveralFilesAndNeverOverwritesOne()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string existing = Path.Combine(agent.Host.Folders.Output, "fox.txt");
        await File.WriteAllTextAsync(existing, "already here", Token);

        JobDetailView job = await agent.RunAsync(new NewJob("fake")
        {
            Values = new Dictionary<string, string>(TestAgent.Fake()) { ["count"] = "2" },
        });

        job.Results.Select(r => r.Name).Should().Equal("fox-2.txt", "fox-3.txt");
        (await File.ReadAllTextAsync(existing, Token)).Should().Be("already here");
        job.Lines.Should().Contain("step 1 of 2").And.Contain("step 2 of 2", "errors are shown too");
        Directory.EnumerateFileSystemEntries(agent.Host.Folders.Work).Should().BeEmpty("a job's work folder goes with it");
    }

    [Fact]
    public async Task JobsQueuedTogetherRunOneAtATimeInOrder()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        List<Job> jobs = [];
        foreach (JobView queued in await agent.QueueAsync(new NewJob("fake") { Values = TestAgent.Fake(), Times = 3 }))
            jobs.Add((await agent.FinishedAsync(queued.Job.Id)).Job);

        jobs.Should().HaveCount(3).And.OnlyContain(j => j.State == JobState.Succeeded);
        jobs.Zip(jobs.Skip(1)).Should().OnlyContain(pair => pair.Second.StartedUtc >= pair.First.FinishedUtc);
    }

    [Theory]
    [InlineData("fail", "The fake tool failed (3).")]
    [InlineData("throw", "The module had an error: a mistake in the module")]
    [InlineData("nothing", "It finished, but made nothing.")]
    [InlineData("empty", "It finished, but its file is missing or empty.")]
    [InlineData("outside", "It made a file outside the output folder, so the file wasn't accepted.")]
    public async Task AJobThatGoesWrongSaysWhyAndTheNextStillRuns(string what, string message)
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        Job job = (await agent.RunFakeAsync(what)).Job;
        (job.State, job.Message).Should().Be((JobState.Failed, message));
        (await agent.RunFakeAsync()).Job.State.Should().Be(JobState.Succeeded);
    }

    [Fact]
    public async Task AResultReachedThroughALinkOutOfTheOutputFolderIsRefused()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string elsewhere = Directory.CreateDirectory(Path.Combine(agent.Folder, "elsewhere")).FullName;
        string link = Path.Combine(agent.Host.Folders.Output, "way-out");
        if (OperatingSystem.IsWindows())
        {
            // A junction: unlike a symbolic link, it needs no special rights.
            var start = new ProcessStartInfo("cmd") { ArgumentList = { "/c", "mklink", "/J", link, elsewhere }, CreateNoWindow = true };
            using Process mklink = Process.Start(start)!;
            await mklink.WaitForExitAsync(Token);
        }
        else
        {
            Directory.CreateSymbolicLink(link, elsewhere);
        }

        (await agent.RunFakeAsync("link")).Job.Message.Should().Contain("outside the output folder");
        File.Exists(Path.Combine(elsewhere, "x.txt")).Should().BeTrue("the module really did write through the link");
        Directory.Delete(link);
    }

    [Fact]
    public async Task AProgramIsNeverLeftWaitingForAnAnswer()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        (await agent.RunFakeAsync("read")).Lines.Should().Contain("input: none");
    }

    [Fact]
    public async Task ACanceledJobLeavesNothingRunning()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string id = await agent.QueueFakeAsync("parent-wait");
        ProcessIdentity child = await ChildAsync(agent, id);

        (await agent.PostAsync($"/jobs/{id}/cancel")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await agent.FinishedAsync(id)).Job.State.Should().Be(JobState.Canceled);
        child.IsRunning.Should().BeFalse("what the program started stops too");
        (await agent.PostAsync($"/jobs/{id}/cancel")).StatusCode.Should().Be(HttpStatusCode.Conflict, "it is over");
    }

    [Fact]
    public async Task AProgramLeftBehindByAFinishedJobIsStopped()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string id = await agent.QueueFakeAsync("parent-leave");
        // On a busy computer it can be stopped before this has read its number. Then there is none, which is as it should be.
        ProcessIdentity? child = ProcessIdentity.Of(int.Parse(await agent.LineAsync(id, "child"), CultureInfo.InvariantCulture));

        (await agent.FinishedAsync(id)).Job.State.Should().Be(JobState.Succeeded);

        (child?.IsRunning ?? false).Should().BeFalse("its parent had gone, but the agent had noted it");
        agent.Sink.Text.Should().Contain("program(s) a job left running");
    }

    /// <summary>
    /// What it leaves behind is looked for twice a second, and a busy computer is slower than that. Windows still knows afterwards
    /// who started what.
    /// </summary>
    [Fact]
    public async Task OnWindowsAProgramStartedJustBeforeItsParentEndedIsStoppedToo()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Elsewhere, one whose parent has gone can't be traced back.");
        var sink = new MemorySink();
        var runner = new ProgramRunner(new DiagLog(sink, new LogRedactor()));
        var tool = new ProgramStart("dotnet", [Path.Combine(AppContext.BaseDirectory, "Modelr.FakeTool.dll"), "parent", "quit"]);
        // More than once: the very first look is slow enough to see it by luck.
        for (int time = 1; time <= 3; time++)
        {
            string? said = null;
            ProcessIdentity? child = null;
            await runner.RunAsync(tool, line =>
            {
                if (!line.StartsWith("child ", StringComparison.Ordinal))
                    return; // the one it started says something too
                said = line;
                child = ProcessIdentity.Of(int.Parse(line["child ".Length..], CultureInfo.InvariantCulture));
            }, Token);

            said.Should().NotBeNull("it said which one it started");
            // On a busy computer it can be stopped before this has read its number. Then there is none, which is as it should be.
            (child?.IsRunning ?? false).Should().BeFalse("nothing a program started outlives it");
        }
        sink.Text.Should().Contain("program(s) a job left running");
    }

    [Fact]
    public async Task AModuleThatWontStopPausesTheQueueInsteadOfRunningTwoJobs()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string id = await agent.QueueFakeAsync("stubborn");
        string next = await agent.QueueFakeAsync();
        await TestAgent.UntilAsync(async () => (await agent.JobAsync(id)).Job.State == JobState.Running, "it starts");
        await agent.PostAsync($"/jobs/{id}/cancel");

        Job job = (await agent.FinishedAsync(id)).Job;
        (job.State, job.Message).Should().Be((JobState.Canceled, "The module didn't stop when asked."));
        (await agent.GetAsync<StatusView>("/status")).Queue.Reason.Should().Contain("Restart the agent");

        // It carries on in the background for a while. Nothing it does then may count.
        await Task.Delay(TimeSpan.FromSeconds(5), Token);
        JobDetailView later = await agent.JobAsync(id);
        (later.Results.Count, later.Lines.Count).Should().Be((0, 0));
        (await agent.JobAsync(next)).Job.State.Should().Be(JobState.Queued);
    }

    [Fact]
    public async Task AWaitingJobCanBeMovedAndCanceled()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        await agent.PostAsync("/queue/pause");
        string first = await agent.QueueFakeAsync();
        string second = await agent.QueueFakeAsync();
        string third = await agent.QueueFakeAsync();

        await agent.PostAsync($"/jobs/{third}/move", new MoveJob(0));
        await agent.PostAsync($"/jobs/{first}/cancel");

        JobsView jobs = await agent.GetAsync<JobsView>("/jobs");
        jobs.Queued.Select(j => j.Job.Id).Should().Equal(third, second);
        jobs.Finished.Single().Job.State.Should().Be(JobState.Canceled);

        await agent.PostAsync("/queue/resume");
        Job ranFirst = (await agent.FinishedAsync(third)).Job;
        Job ranSecond = (await agent.FinishedAsync(second)).Job;
        (ranSecond.StartedUtc >= ranFirst.FinishedUtc).Should().BeTrue();
    }

    private static async Task<ProcessIdentity> ChildAsync(TestAgent agent, string job)
    {
        int id = int.Parse(await agent.LineAsync(job, "child"), CultureInfo.InvariantCulture);
        return ProcessIdentity.Of(id) ?? throw new InvalidOperationException("The child has already gone.");
    }
}
