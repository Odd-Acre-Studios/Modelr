using System.Net;
using Modelr.Agent.Modules;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;
using Modelr.Modules.Fake;

namespace Modelr.Agent.Tests;

public sealed class ModuleTests
{
    private static readonly NewJob SetUpNeedy = new("needy") { Kind = JobKind.Setup };

    [Fact]
    public async Task ABrokenModuleSaysWhyAndLeavesTheOthersWorking()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        Dictionary<string, ModuleView> modules = (await agent.GetAsync<List<ModuleView>>("/modules")).ToDictionary(m => m.Id);

        modules["BrokenModule"].State.Should().Be(ModuleState.Unavailable);
        modules["BrokenModule"].Problem.Should().Contain("it is broken on purpose");
        modules["uncheckable"].State.Should().Be(ModuleState.Unavailable);
        modules["uncheckable"].Problem.Should().Contain("the check broke on purpose");
        modules["fake"].State.Should().Be(ModuleState.Ready);
        modules["fake"].Description!.Inputs.Should().HaveCount(5, "the app builds its form from these");

        (await agent.PostAsync("/jobs", new NewJob("BrokenModule"))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await agent.RunFakeAsync()).Job.State.Should().Be(JobState.Succeeded);
    }

    [Fact]
    public async Task SettingUpPutsOnlyWhatIsMissingInPlace()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        (await agent.RunAsync(new NewJob("needy"))).Job.Message.Should().Contain("isn't set up yet");
        await File.WriteAllTextAsync(Path.Combine(agent.Host.Folders.Tools, "first-1.0"), "", TestContext.Current.CancellationToken);

        (await agent.GetAsync<List<RequirementView>>("/modules/needy/setup")).Select(r => r.Id).Should().Equal("second-2.0");
        JobDetailView setup = await agent.RunAsync(SetUpNeedy);

        setup.Job.State.Should().Be(JobState.Succeeded, setup.Job.Message);
        setup.Lines.Should().Equal("Put second-2.0 in place", "Everything is in place.");
        (await agent.RunAsync(new NewJob("needy"))).Job.State.Should().Be(JobState.Succeeded);
        (await agent.RunAsync(SetUpNeedy)).Lines.Should().Equal("Everything was already in place.");
    }

    [Fact]
    public async Task SettingUpDoesNothingIfTheDiskIsTooFull()
    {
        await using TestAgent agent = await TestAgent.StartAsync(machine: new FakeMachine { Free = 1500 });
        (await agent.RunAsync(SetUpNeedy)).Job.Message.Should().Contain("enough free space");
        Directory.EnumerateFiles(agent.Host.Folders.Tools).Should().BeEmpty();
    }

    /// <summary>
    /// The Image module's setup for real: uv and mflux downloaded and installed, on a Mac. Only in CI's Mac job
    /// (MODELR_REAL_SETUP), because it takes a few minutes and about 1 GB.
    /// </summary>
    [Fact]
    public async Task TheImageModuleSetsItselfUpOnAMac()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("MODELR_REAL_SETUP") == "1", "Only on CI's Mac.");
        await using TestAgent agent = await TestAgent.StartAsync();
        (await agent.GetAsync<List<ModuleView>>("/modules")).Single(m => m.Id == "image").State.Should().Be(ModuleState.NeedsSetup);

        string id = (await agent.QueueAsync(new NewJob("image") { Kind = JobKind.Setup })).Single().Job.Id;
        JobDetailView setup = null!;
        for (int minutes = 0; minutes < 15 && (setup = await agent.JobAsync(id)).Job.State is JobState.Queued or JobState.Running; minutes++)
            await Task.Delay(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);

        setup.Job.State.Should().Be(JobState.Succeeded, string.Join("\n", setup.Lines.TakeLast(30)) + "\n" + setup.Job.Message);
        (await agent.GetAsync<List<ModuleView>>("/modules")).Single(m => m.Id == "image").State.Should().Be(ModuleState.Ready);
        (await agent.RunAsync(new NewJob("image") { Kind = JobKind.Setup })).Lines.Should().Equal("Everything was already in place.");
    }

    /// <summary>Runs against every module the agent finds, so a new one is covered without writing this again.</summary>
    [Fact]
    public async Task EveryRealModuleLoadsWithAUsableDescription()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        foreach (ModuleEntry entry in agent.Host.Modules.Entries.Where(e => e.Module is { } m && m.GetType().Assembly != typeof(FakeModule).Assembly))
        {
            entry.Module!.Description.Makes.Should().NotBeEmpty(entry.Id);
            entry.Module.Requirements.Select(r => r.Id).Should().OnlyHaveUniqueItems(entry.Id);
        }
        agent.Host.Modules.Entries.Where(e => e.Module is null).Select(e => e.Id).Should().Equal("BrokenModule");
    }
}
