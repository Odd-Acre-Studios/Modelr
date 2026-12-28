using Modelr.Client.Lab;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;
using Modelr.TestSupport;

namespace Modelr.Client.Tests;

/// <summary>Real fights of the invented game, through the real agent and the real playtest module.</summary>
public sealed class LabRunnerTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private LocalAgent _agent = null!;
    private AgentClient _client = null!;
    private LabRunner _runner = null!;
    private LabBuild _build = null!;
    private ModuleDescription _module = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _agent = await LocalAgent.StartAsync();
        _client = _agent.Client();
        var log = new DiagLog(new Silent(), new LogRedactor());
        var preferences = new Preferences(new AppSettingsFile(Path.Combine(_folder, "settings.json")), log);
        var results = new ResultFiles(Path.Combine(_folder, "results.json"));
        _runner = new LabRunner(new Making(preferences, results, log), new ResultKeeper(preferences, results, log), new AgentControl(() => _client, log),
            TimeProvider.System, Path.Combine(_folder, "results"));
        _build = (await LabBuild.OpenAsync(PaperKnightsBuild.Make(_folder), Path.Combine(_folder, "programs"), Token)).Build!;
        _module = (await _client.ModulesAsync(Token)).Single(m => m.Id == LabRunner.Module).Description!;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _agent.DisposeAsync();
        await TestFolder.DeleteAsync(_folder);
    }

    [Fact]
    public async Task TwoHeroesAreComparedAndMoreFightsAddUp()
    {
        LabRun run = await StartAsync(LabSetup.For(_build.Guide) with { Ask = LabAsk.Compare, Others = [_build.Guide.Heroes[1]], Fights = 20 });
        run.Entries.Select(e => e.Name).Should().Equal("Sir Fold", "The squire");
        JobText.Title((await _client.JobAsync(run.Entries[1].Jobs[0].Id, Token)).Job, "Game playtest").Should().Be("Game playtest: lab-50-squire");
        run = await FinishAsync(run);

        // Seeds 4 to 23: two of them take too long, and the rest is up to the hero.
        LabScore fold = run.Entries[0].Score, squire = run.Entries[1].Score;
        (fold.Fights, fold.Slow, fold.Broken).Should().Be((20, 2, 0));
        (fold.Won + fold.Died).Should().Be(18);
        squire.Won.Should().BeGreaterThan(fold.Won);
        fold.Average.Should().BeInRange(1.5, 5);
        run.SecondsAFight.Should().BePositive();
        run.InShort().Should().Contain("Tower floor 50");

        LabSent more = await _runner.MoreAsync(_client, _module, _build, run, _ => { }, Token);
        more.Problem.Should().BeNull();
        more.Run!.Fights.Should().Be(40);
        more.Run.IsDone.Should().BeFalse();
        LabRun both = await FinishAsync(more.Run);
        both.Entries[0].Score.Fights.Should().Be(40);
        (await _client.JobAsync(both.Entries[0].Jobs[1].Id, Token)).Job.Values["seed"].Should().Be("24", "they are other fights");
        (await _client.FilesAsync(Token)).Count(f => f.FromPc).Should().Be(1, "the build is sent once");
    }

    [Fact]
    public async Task WhatIsCanceledOrGoneIsSaidSo()
    {
        LabRun run = await StartAsync(LabSetup.For(_build.Guide) with { Levels = [50, 80] });
        (await _runner.StopAsync(run)).Should().BeNull();
        run = await FinishAsync(run);
        run.Entries.Select(e => e.Problem).Should().AllBe("Canceled");
        run.InShort().Should().Be("None of the fights came back.");

        LabRun unknown = run with { Entries = [run.Entries[0] with { Jobs = [new LabJob("nothing")] }] };
        (await _runner.CollectAsync(_client, await _client.JobsAsync(Token), unknown, _build.Guide, Token)).Entries[0].Problem.Should().Contain("no longer knows");
    }

    [Fact]
    public async Task TooManyAtOnceAreNotSent()
    {
        LabSetup setup = LabSetup.For(_build.Guide) with { Levels = [.. Enumerable.Range(1, 201)] };
        LabSent sent = await _runner.StartAsync(_client, _module, _build, setup, [new LabPlan("x", setup.Hero, setup.Rules)], _ => { }, Token);
        sent.Run.Should().BeNull();
        sent.Problem.Should().Contain("201");
    }

    [Theory]
    [InlineData(10, null, "about a minute")]
    [InlineData(1200, null, "about 60 minutes")]
    [InlineData(1000, 9.0, "about 2.5 hours")]
    [InlineData(100_000, 9.0, "about 10 days")]
    public void HowLongItTakesIsSaidInWords(int fights, double? seconds, string expected) => LabRunner.Long(fights, seconds).Should().Be(expected);

    private async Task<LabRun> StartAsync(LabSetup setup)
    {
        (IReadOnlyList<LabPlan> plans, string? problem) = LabPlans.Make(_build.Guide, setup, new Dictionary<string, LabRoll>(), []);
        problem.Should().BeNull();
        LabSent sent = await _runner.StartAsync(_client, _module, _build, setup, plans, _ => { }, Token);
        sent.Problem.Should().BeNull();
        return sent.Run!;
    }

    private async Task<LabRun> FinishAsync(LabRun run)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (!run.IsDone)
        {
            (DateTime.UtcNow < until).Should().BeTrue("the fights end");
            await Task.Delay(100, Token);
            run = await _runner.CollectAsync(_client, await _client.JobsAsync(Token), run, _build.Guide, Token);
        }
        return run;
    }
}
