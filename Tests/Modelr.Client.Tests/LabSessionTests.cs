using Modelr.Client.Lab;
using Modelr.Core.Diagnostics;
using Modelr.Core.Modules;
using Modelr.TestSupport;

namespace Modelr.Client.Tests;

/// <summary>The Fight lab as it is used, with the invented game's own rules program.</summary>
public sealed class LabSessionTests : IAsyncDisposable
{
    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private readonly LabGuide _guide = PaperKnightsBuild.Read();
    private readonly List<LabSession> _sessions = [];
    private AgentClient? _client;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        _sessions.ForEach(s => s.Dispose());
        _client?.Dispose();
        await TestFolder.DeleteAsync(_folder);
    }

    [Fact]
    public async Task ABuildAndWhatWasFilledInAreThereAgainNextTime()
    {
        LabSession first = await OpenAsync();
        first.CanRun.Should().BeTrue();
        (first.Fights, first.IsTimed, first.Before.Count).Should().Be((100, false, first.Answer.Numbers.Count));
        await first.ChangeAsync(s => s with { Levels = [50, 70], Fights = 400 });
        await first.KeepAsync(" Mine ");
        first.Dispose();

        LabSession next = Session(p => new LabProgram(p));
        await next.ResumeAsync(Token);
        next.Build!.Title.Should().Be("Paper Knights 2.1");
        (next.Fights, next.Setup.Hero.Name).Should().Be((800, "Mine"));
        next.Heroes.Select(h => h.Name).Should().Equal("Sir Fold", "The squire", "Mine");

        // A file that is no build leaves everything as it is.
        await next.OpenAsync(Path.Combine(_folder, "missing.zip"), Token);
        next.Problem.Should().NotBeNull();
        next.Build.Should().NotBeNull();
        await next.ChangeAsync(s => s with { Levels = [] });
        next.Problem.Should().BeNull();
        next.CanRun.Should().BeFalse();
    }

    [Fact]
    public async Task ASaveBringsItsHeroAndItsSpareGear()
    {
        LabSession session = await OpenAsync();
        string save = Path.Combine(_folder, "knight.json");
        await File.WriteAllTextAsync(save, PaperKnightsBuild.Save, Token);
        (await session.ImportAsync(save)).Should().BeTrue();
        session.Setup.Hero.Name.Should().Be("knight");
        session.ToTry("Head").Select(t => t.Name).Should().Equal(["Sir Fold: Head", "Spare: Plain Hat 9, Health"], "the squire's hat is on already");

        await File.WriteAllTextAsync(save, "torn", Token);
        (await session.ImportAsync(save)).Should().BeFalse();
        session.Problem.Should().Contain("can't be read");
        await File.WriteAllTextAsync(save, "{}", Token);
        (await session.ImportAsync(save)).Should().BeFalse();
        session.Problem.Should().Contain("can't be used");
        session.Setup.Hero.Name.Should().Be("knight");
    }

    [Fact]
    public async Task HeroesAreKeptReplacedAndForgotten()
    {
        LabSession session = await OpenAsync();
        (await session.KeepAsync("  ")).Should().BeFalse();
        (await session.KeepAsync("The squire")).Should().BeFalse("the build has one");
        (await session.KeepAsync("Mine")).Should().BeTrue();
        await session.StartFromAsync(_guide.Heroes[1]);
        await session.ChangeAsync(s => s with { Ask = LabAsk.Compare, Others = [session.Kept[0]] });
        session.Plans.Select(p => p.Name).Should().Equal("The squire", "Mine");
        await session.ForgetAsync("Mine");
        session.Kept.Should().BeEmpty();
        session.Setup.Others.Should().BeEmpty();
    }

    [Fact]
    public async Task GoalsAreReachedOrItSaysTheyCannotBe()
    {
        LabSession session = await OpenAsync();
        (await session.FitAsync()).Should().Contain("Add a goal");
        await session.ChangeAsync(s => s with { Goals = [new LabGoal("Power", 15)] });
        session.GoalsMissed.Should().Be(1);
        (await session.FitAsync()).Should().Contain("All goals are met");
        session.GoalsMissed.Should().Be(0);
        await session.ChangeAsync(s => s with { Goals = [new LabGoal("Power", 9000)] });
        (await session.FitAsync()).Should().Contain("can't reach every goal");
    }

    [Fact]
    public async Task OnlyTheNewestAnswerIsShown()
    {
        var slow = new SlowProgram();
        LabSession session = Session(_ => slow);
        Task open = session.OpenAsync(PaperKnightsBuild.Make(_folder), Token);
        await slow.AnswerAllAsync(open);
        Task[] drags = [.. Enumerable.Range(11, 9).Select(level => session.ChangeHeroAsync(h => h with { Level = level }))];
        session.CanRun.Should().BeFalse("the rules haven't answered yet");
        int before = slow.Asked;
        await slow.AnswerAllAsync(Task.WhenAll(drags));
        session.Answer.Hero!.Level.Should().Be(19);
        (slow.Asked - before).Should().BeLessThan(9, "those between are skipped");
        session.CanRun.Should().BeTrue();
    }

    [Fact]
    public async Task FightsAreRememberedUntilTheyAreDone()
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        _client = agent.Client();
        LabSession session = await OpenAsync();
        ModuleDescription module = (await _client.ModulesAsync(Token)).Single(m => m.Id == LabRunner.Module).Description!;
        await session.ChangeAsync(s => s with { Fights = 20 });
        (await session.StartAsync(_client, module, _ => { }, Token)).Should().BeTrue();
        (await session.MoreAsync(_client, module, _ => { }, Token)).Should().BeFalse("these aren't done");
        session.Dispose();

        // The app is closed and opened again while they run.
        LabSession next = Session(p => new LabProgram(p));
        await next.ResumeAsync(Token);
        next.Run!.IsDone.Should().BeFalse();
        for (int i = 0; i < 200 && !next.Run!.IsDone; i++)
        {
            await Task.Delay(200, Token);
            await next.CollectAsync(_client, await _client.JobsAsync(Token), Token);
        }
        next.Run!.Entries[0].Score.Fights.Should().Be(20);
        next.IsTimed.Should().BeTrue();
        (await next.MoreAsync(_client, module, _ => { }, Token)).Should().BeTrue();
        next.Run!.Fights.Should().Be(40);
        await next.StopAsync();
    }

    [Fact]
    public void APieceKeepsWhatItsNewKindRarityOrLevelAllows()
    {
        LabPiece sword = _guide.Heroes[1].Wears("Hand")!;
        LabEdits.OfType(_guide, sword, "Hat").Should().Match<LabPiece>(p => p.Power == "" && p.Bonuses.Count == 1 && p.Bonuses[0].Stat == "Haste");
        LabEdits.OfType(_guide, sword, "Spoon").Should().Be(sword);
        LabEdits.OfRarity(_guide, sword, "Plain").Should().Match<LabPiece>(p => p.Power == "" && p.Bonuses.Count == 1);
        LabEdits.HasRoom(_guide, sword).Should().BeFalse();
        LabEdits.HasRoom(_guide, sword with { Bonuses = [] }).Should().BeTrue();
        LabEdits.Free(_guide, sword, "Haste").Select(b => b.Id).Should().Equal("Haste");

        // Halfway between worst and best stays halfway.
        LabRoll before = new("Power", 10, 30), after = new("Power", 100, 200);
        LabPiece grown = LabEdits.OfLevel(sword with { Bonuses = [new LabBonus("Power", 20)] }, 9, [before], [after]);
        (grown.Level, grown.Bonuses[0].Value).Should().Be((9, 150f));
    }

    [Fact]
    public void TalentsFollowTheTree()
    {
        LabHero bare = _guide.Heroes[0] with { Talents = [] };
        LabEdits.CanLearn(_guide, bare, "Origami").Should().BeFalse("nothing leads there yet");
        LabHero one = LabEdits.Learn(_guide, bare, "Crease");
        LabEdits.CanLearn(_guide, one, "Origami").Should().BeFalse("Crease isn't full");
        LabHero crane = LabEdits.Learn(_guide, LabEdits.Learn(_guide, one, "Crease"), "Origami");
        crane.Talents.Should().Equal(new LabPoints("Crease", 2), new LabPoints("Origami", 1));
        LabEdits.CanLearn(_guide, crane, "Confetti").Should().BeFalse("its rival is taken");
        LabEdits.Learn(_guide, crane, "Crease").Should().Be(crane, "it is full");
        LabEdits.Unlearn(_guide, crane, "Crease").Talents.Should().Equal([new LabPoints("Crease", 1)], "nothing leads to Origami any more");
    }

    private async Task<LabSession> OpenAsync()
    {
        LabSession session = Session(p => new LabProgram(p));
        await session.OpenAsync(PaperKnightsBuild.Make(_folder), Token);
        session.Problem.Should().BeNull();
        return session;
    }

    private LabSession Session(Func<string, ILabProgram> start)
    {
        var log = new DiagLog(new Silent(), new LogRedactor());
        var preferences = new Preferences(new AppSettingsFile(Path.Combine(_folder, "settings.json")), log);
        var results = new ResultFiles(Path.Combine(_folder, "results.json"));
        var runner = new LabRunner(new Making(preferences, results, log), new ResultKeeper(preferences, results, log), new AgentControl(() => _client, log),
            TimeProvider.System, Path.Combine(_folder, "results"));
        var session = new LabSession(runner, Path.Combine(_folder, "lab"), start);
        _sessions.Add(session);
        return session;
    }

    /// <summary>Rules that answer only when told to.</summary>
    private sealed class SlowProgram : ILabProgram
    {
        private readonly Queue<(LabQuestion Question, TaskCompletionSource<LabAnswer> Answer)> _open = [];

        public int Asked { get; private set; }

        public Task<LabAnswer> AskAsync(LabQuestion question, CancellationToken cancellationToken)
        {
            Asked++;
            var answer = new TaskCompletionSource<LabAnswer>();
            _open.Enqueue((question, answer));
            return answer.Task;
        }

        public async Task AnswerAllAsync(Task until)
        {
            while (!until.IsCompleted)
            {
                if (_open.TryDequeue(out var next))
                    next.Answer.SetResult(new LabAnswer { Hero = next.Question.Hero, Rolls = [new LabRoll("Power", 1, 2)] });
                await Task.Delay(1, Token);
            }
            await until;
        }

        public void Dispose()
        {
        }
    }
}
