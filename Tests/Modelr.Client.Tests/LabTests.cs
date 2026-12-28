using Modelr.Client.Lab;
using Modelr.Core.Api;
using Modelr.TestSupport;

namespace Modelr.Client.Tests;

/// <summary>What the Fight lab makes of a build and a question, before anything is fought.</summary>
public sealed class LabTests : IAsyncLifetime
{
    private static readonly IReadOnlyDictionary<string, LabRoll> NoRolls = new Dictionary<string, LabRoll>();

    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private readonly LabGuide _guide = PaperKnightsBuild.Read();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private LabSetup Setup => LabSetup.For(_guide);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await TestFolder.DeleteAsync(_folder);

    [Fact]
    public async Task ABuildIsOpenedAndItsProgramAnswers()
    {
        LabBuild build = await OpenAsync(PaperKnightsBuild.Make(_folder));
        build.Title.Should().Be("Paper Knights 2.1");
        using var program = new LabProgram(build.Program);

        LabAnswer answer = await program.AskAsync(new LabQuestion("sheet") { Hero = _guide.Heroes[0], Play = "height=50" }, Token);
        answer.Error.Should().BeEmpty();
        answer.Numbers.Single(n => n.Id == "Attack").Value.Should().Be(110_000);
        answer.TalentPoints.Should().Be(8);
        answer.Hero!.Gear[0].IsSame(_guide.Heroes[0].Gear[0]).Should().BeTrue("the hero goes there and back unchanged");

        // Two at once still each get their own.
        LabAnswer[] both = await Task.WhenAll(_guide.Heroes.Select(h => program.AskAsync(new LabQuestion("sheet") { Hero = h }, Token)));
        both.Select(a => a.Hero!.Name).Should().Equal("Sir Fold", "The squire");
    }

    [Fact]
    public async Task AProgramThatEndsOrTalksNonsenseIsSaidSoAndStartsAgain()
    {
        LabBuild build = await OpenAsync(PaperKnightsBuild.Make(_folder));
        using var program = new LabProgram(build.Program);
        LabHero hero = _guide.Heroes[0];
        (await program.AskAsync(new LabQuestion("sheet") { Hero = hero with { Name = "Crash" } }, Token)).Error.Should().Contain("stopped");
        (await program.AskAsync(new LabQuestion("sheet") { Hero = hero with { Name = "Garble" } }, Token)).Error.Should().Contain("can't be read");
        (await program.AskAsync(new LabQuestion("sheet") { Hero = hero }, Token)).Error.Should().BeEmpty();

        using var missing = new LabProgram(Path.Combine(_folder, "nothing.exe"));
        (await missing.AskAsync(new LabQuestion("sheet"), Token)).Error.Should().Contain("couldn't be used");
    }

    [Fact]
    public async Task ABuildThatCantBeUsedSaysWhy()
    {
        async Task<string?> Why(string path) => (await LabBuild.OpenAsync(path, Path.Combine(_folder, "programs"), Token)).Problem;
        (await Why(Path.Combine(_folder, "gone.zip"))).Should().Contain("isn't there any more");
        (await Why(PaperKnightsBuild.Make(_folder, guide: "", name: "old.zip"))).Should().Contain("nothing for the Fight lab");
        (await Why(PaperKnightsBuild.Make(_folder, guide: """{ "contract": 2 }""", name: "new.zip"))).Should().Contain("newer Modelr");
        (await Why(PaperKnightsBuild.Make(_folder, guide: """{ "contract": 1 }""", name: "empty.zip"))).Should().Contain("missing");
        (await Why(PaperKnightsBuild.Make(_folder, guide: "{", name: "torn.zip"))).Should().Contain("can't be read");
        string outside = PaperKnightsBuild.Guide.Replace("\"rules/", "\"../rules/", StringComparison.Ordinal);
        (await Why(PaperKnightsBuild.Make(_folder, guide: outside, name: "outside.zip"))).Should().Contain("program is missing");
        string damaged = Path.Combine(_folder, "damaged.zip");
        await File.WriteAllTextAsync(damaged, "not a zip", Token);
        (await Why(damaged)).Should().Contain("can't be read");
    }

    [Fact]
    public async Task OnlyTheProgramOfTheOpenBuildIsKept()
    {
        LabBuild first = await OpenAsync(PaperKnightsBuild.Make(_folder)), second = await OpenAsync(PaperKnightsBuild.Make(_folder, name: "other.zip"));
        File.Exists(second.Program).Should().BeTrue();
        File.Exists(first.Program).Should().BeFalse();
        Directory.EnumerateFiles(Path.Combine(_folder, "programs"), "playtest.json", SearchOption.AllDirectories).Should().BeEmpty("the game itself stays in the zip");
    }

    [Fact]
    public void AScenarioIsOneLineWithTheWordsAndTheHero()
    {
        LabSetup setup = Setup with { Fight = new Dictionary<string, int> { ["dragon"] = 2 }, Rules = new Dictionary<string, int> { ["sharp"] = 120, ["wind"] = 0 } };
        LabPlan plan = Plans(setup)[0];
        LabPlans.Words(_guide, setup, plan, 80).Should().Be("height=80 player=2 dragon=2 sharp=120", "what is as in the game is left out");
        string scenario = LabPlans.Scenario(_guide, setup, plan, 80);
        scenario.Should().StartWith("{\"play\":\"height=80 ").And.NotContain("\n").And.Contain("\"hero\":{\"name\":\"Sir Fold\"");
        LabPlans.TooLong(scenario).Should().BeNull();
        LabPlans.TooLong(new string('x', 10_001)).Should().Contain("10,001");
    }

    [Fact]
    public void EveryMixOfThePiecesIsTried()
    {
        LabHero squire = _guide.Heroes[1];
        LabSetup setup = Setup with
        {
            Ask = LabAsk.Best,
            Tries = [new("the squire's sword", squire.Gear[0]), new("the squire's hat", squire.Gear[1]), new("what it wears", Setup.Hero.Gear[1])],
        };
        IReadOnlyList<LabPlan> plans = Plans(setup);
        plans.Select(p => p.Name).Should().Equal("As it is", "the squire's hat", "the squire's sword", "the squire's sword, the squire's hat");
        plans[3].Hero.Gear.Select(g => g.Level).Should().Equal(6, 6);

        LabTry[] many = [.. Enumerable.Range(1, 10).SelectMany(i => squire.Gear.Select(g => new LabTry($"{g.Slot} {i}", g with { Level = i + 10 })))];
        LabPlans.Make(_guide, setup with { Tries = many }, NoRolls, []).Problem.Should().Contain("121 mixes");
        LabPlans.Make(_guide, setup with { Tries = [] }, NoRolls, []).Problem.Should().NotBeNull();
    }

    [Fact]
    public async Task OneMoreGoodRollOfEachIsTried()
    {
        LabBuild build = await OpenAsync(PaperKnightsBuild.Make(_folder));
        using var program = new LabProgram(build.Program);
        IReadOnlyDictionary<string, LabRoll> rolls = await LabPlans.RollsAsync(program, _guide, Setup.Hero, Token);
        (IReadOnlyList<LabPlan> plans, string? problem) = LabPlans.Make(_guide, Setup with { Ask = LabAsk.Worth, Bonuses = ["Power", "Health"] }, rolls, []);
        problem.Should().BeNull();
        plans.Select(p => p.Name).Should().Equal("As it is", "+ 14% Power", "+ 190 Health");
        plans[1].Hero.Extra.Should().Equal(new LabBonus("Power", 14));
        plans[0].Hero.Extra.Should().BeEmpty();
    }

    [Fact]
    public void ANumberIsSteppedThrough()
    {
        LabSetup rule = Setup with { Ask = LabAsk.Step, Step = new(true, "sharp", 50, 150, 4) };
        Plans(rule).Select(p => p.Rules["sharp"]).Should().Equal(50, 75, 100, 125, 150);
        LabPlans.Make(_guide, rule with { Step = new(true, "sharp", 5, 150, 4) }, NoRolls, []).Problem.Should().Be("Sharpness goes from 10 to 300.");

        IReadOnlyList<LabNumber> numbers = [new LabNumber { Id = "Haste", Value = 9.5f, Percent = true }];
        LabSetup bonus = Setup with { Ask = LabAsk.Step, Step = new(false, "Haste", 9.5, 49.5, 2) };
        (IReadOnlyList<LabPlan> plans, string? problem) = LabPlans.Make(_guide, bonus, NoRolls, numbers);
        problem.Should().BeNull();
        plans.Select(p => (p.Name, p.X)).Should().Equal(("9.5%", 9.5), ("29.5%", 29.5), ("49.5%", 49.5));
        plans.Select(p => p.Hero.Extra.Sum(e => e.Value)).Should().Equal(0, 20, 40);

        string? Why(double from, double to) => LabPlans.Make(_guide, bonus with { Step = new(false, "Haste", from, to, 2) }, NoRolls, numbers).Problem;
        Why(0, 40).Should().Contain("already has 9.5% Haste");
        Why(20, 60).Should().Contain("More than 50% Haste does nothing");
        Why(30, 20).Should().Contain("from a lower number");
    }

    [Fact]
    public void ACopiedSetupComesBackWithOnlyWhatTheBuildKnows()
    {
        LabSetup setup = Setup with
        {
            Ask = LabAsk.Compare, Levels = [80, 50, 80, 999], Fights = 400, Bonuses = ["Power", "Luck"], Others = [_guide.Heroes[1]],
            Rules = new Dictionary<string, int> { ["sharp"] = 200, ["moon"] = 3, ["wind"] = 99 },
        };
        (LabSetup? read, string? problem) = LabSetup.Read(setup.Write(), _guide);
        problem.Should().BeNull();
        read!.Levels.Should().Equal(50, 80);
        read.Bonuses.Should().Equal("Power");
        read.Rules.Should().Equal(new Dictionary<string, int> { ["sharp"] = 200 });
        (read.Ask, read.Fights, read.Others[0].Name).Should().Be((LabAsk.Compare, 400, "The squire"));

        LabSetup.Read("a shopping list", _guide).Problem.Should().Contain("Copy setup");
        LabSetup.Read(null, _guide).Problem.Should().NotBeNull();
        LabSetup.Read("{}", _guide).Problem.Should().NotBeNull();
    }

    [Fact]
    public void WhatWasFilledInIsRemembered()
    {
        var store = new LabFile<LabState>(Path.Combine(_folder, "lab", "lab.json"));
        store.Load().Setup.Should().BeNull();
        store.Save(new LabState { Build = "x.zip", Setup = Setup, Heroes = _guide.Heroes, SecondsAFight = 2.5 }).Should().BeNull();
        LabState back = store.Load();
        back.Setup!.Write().Should().Be(Setup.Write());
        (back.Build, back.Heroes.Count, back.SecondsAFight).Should().Be(("x.zip", 2, 2.5));

        File.WriteAllText(Path.Combine(_folder, "lab", "lab.json"), "torn");
        store.Load().Should().Be(new LabState { Heroes = store.Load().Heroes, Spares = store.Load().Spares });
    }

    [Fact]
    public void ADifferenceHasToBeClearToBeCalledOne()
    {
        static LabScore Of(int won, int fights = 100) => new() { Won = won, Fights = fights, Died = fights - won };
        Of(60).Against(Of(50)).Should().Be(LabVerdict.TooClose);
        Of(70).Against(Of(50)).Should().Be(LabVerdict.Better);
        Of(30).Against(Of(50)).Should().Be(LabVerdict.Worse);
        Of(600, 1000).Against(Of(500, 1000)).Should().Be(LabVerdict.Better, "more fights show smaller differences");
        Of(65).Against(Of(50)).Should().Be(LabVerdict.Better);
        Of(65).Against(Of(50), compared: 50).Should().Be(LabVerdict.TooClose, "one of fifty is always lucky");
        Of(0).Against(Of(0)).Should().Be(LabVerdict.TooClose);
        new LabScore().Against(Of(50)).Should().Be(LabVerdict.TooClose);

        (double low, double high) = Of(50).Range();
        low.Should().BeApproximately(0.404, 0.001);
        high.Should().BeApproximately(0.596, 0.001);
        Of(0).Range().Low.Should().Be(0);
        new[] { 100, 400, 1000 }.Select(LabScore.OffBy).Should().Equal(10, 5, 3);
    }

    [Theory]
    [InlineData(LabAsk.Best, 80, "\"b\" is best at Tower floor 5: 80% instead of 50%.")]
    [InlineData(LabAsk.Best, 52, "Nothing clearly beats \"a\" at Tower floor 5.")]
    [InlineData(LabAsk.Step, 80, "Wind at b is best at Tower floor 5: 80% instead of 50%.")]
    [InlineData(LabAsk.Step, 52, "Changing Wind makes no clear difference at Tower floor 5.")]
    [InlineData(LabAsk.Step, 20, "Wind is best left at a at Tower floor 5. At b it is 20% instead of 50%.")]
    public void TheAnswerIsASentence(LabAsk ask, int won, string expected)
    {
        LabEntry Entry(int plan, string name, int wins) => new(plan, name, 5)
        {
            Jobs = [new LabJob(name) { Score = new LabScore { Won = wins, Died = 100 - wins, Fights = 100 } }],
        };
        var run = new LabRun { Ask = ask, Stepped = "Wind", LevelName = "Tower floor", Clock = 4, Build = "Paper Knights 2.1", Fights = 100, Entries = [Entry(0, "a", 50), Entry(1, "b", won)] };
        run.InShort().Should().Be(expected);
        run.Text().Should().Contain(expected).And.Contain("a | 50% | 40% to 60% | 50% | 0% | 0.0 | measured against");
        (run with { Entries = [run.Entries[0]] }).InShort().Should().Be("a wins 50% of the fights in time at Tower floor 5.");
        (run with { Entries = [Entry(0, "a", 50) with { Jobs = [new LabJob("1")] }] }).InShort().Should().Contain("on their way");
    }

    private async Task<LabBuild> OpenAsync(string path)
    {
        (LabBuild? build, string? problem) = await LabBuild.OpenAsync(path, Path.Combine(_folder, "programs"), Token);
        problem.Should().BeNull();
        return build!;
    }

    private IReadOnlyList<LabPlan> Plans(LabSetup setup)
    {
        (IReadOnlyList<LabPlan> plans, string? problem) = LabPlans.Make(_guide, setup, NoRolls, []);
        problem.Should().BeNull();
        return plans;
    }
}
