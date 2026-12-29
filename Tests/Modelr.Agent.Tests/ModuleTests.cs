using System.Net;
using System.Net.Http.Json;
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
        modules["fake"].Description!.Inputs.Should().HaveCount(6, "the app builds its form from these");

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

    /// <summary>
    /// A module can offer several AI models. Each says whether it is set up; a job uses the one chosen, or the first; and
    /// one that isn't set up is set up on its own, when it is chosen.
    /// </summary>
    [Fact]
    public async Task EachModelIsReportedSetUpOnItsOwnAndUsedWhenChosen()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        ModuleView fake = (await agent.GetAsync<List<ModuleView>>("/modules")).Single(m => m.Id == "fake");
        fake.State.Should().Be(ModuleState.Ready, "one of its models is set up");
        fake.Description!.Models.Select(m => m.Name).Should().Equal("Quick fake", "Detailed fake");
        fake.Models.Select(m => (m.Id, m.Missing.Count)).Should().Equal(("quick", 0), ("detailed", 1));
        fake.Models[1].Missing[0].Plan.Should().Be("Put detailed-model-1.0 in place");

        NewJob Write(string? model) => new("fake") { Values = new Dictionary<string, string> { ["prompt"] = "x", ["name"] = "m", ["do"] = "model" }, Model = model };
        JobDetailView first = await agent.RunAsync(Write(null));
        first.Job.Model.Should().Be("quick", "its first, unless another is chosen");
        (await agent.ReadResultAsync(first)).Should().Be("quick");

        (await agent.RunAsync(Write("detailed"))).Job.Message.Should().Contain("This model isn't set up yet");
        JobDetailView setup = await agent.RunAsync(new NewJob("fake") { Kind = JobKind.Setup, Model = "detailed" });
        setup.Lines.Should().Equal("Put detailed-model-1.0 in place", "Everything is in place.");
        JobDetailView detailed = await agent.RunAsync(Write("detailed"));
        (await agent.ReadResultAsync(detailed)).Should().Be("detailed");

        HttpResponseMessage unknown = await agent.PostAsync("/jobs", Write("enormous"));
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await unknown.Content.ReadFromJsonAsync<ApiProblem>(ApiJson.Options, TestContext.Current.CancellationToken))!.Fields!["model"]
            .Should().Contain("no such model");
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
            // Each AI model says what it is, how big it is and its license, to choose by. Game-ready, Blender and Playtest use none.
            foreach (ModelDescription model in entry.Module.Description.Models)
            {
                model.About.Should().NotBeNullOrWhiteSpace(model.Id);
                model.Facts.Select(f => f.Name).Should().Contain(["Size", "Makes", "License", "From"], model.Id);
            }
            if (entry.Id is not ("game-ready" or "blender" or "playtest"))
                entry.Module.Description.Models.Should().NotBeEmpty(entry.Id + " says which model it uses");
        }
        agent.Host.Modules.Entries.Where(e => e.Module is null).Select(e => e.Id).Should().Equal("BrokenModule");
    }
}
