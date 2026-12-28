using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Core.Modules;

namespace Modelr.Client.Lab;

/// <summary>
/// The Fight lab while it is open: the build, what is filled in, what the build's rules say about it, and the fights. It stays on
/// the caller's thread between steps, so a screen can show it as it changes.
/// </summary>
/// <param name="folder">Where it keeps its own files on this PC.</param>
/// <param name="start">Starts a build's rules program.</param>
public sealed class LabSession(LabRunner runner, string folder, Func<string, ILabProgram> start) : IDisposable
{
    private readonly LabFile<LabState> _stateFile = new(Path.Combine(folder, "lab.json"));
    private readonly LabFile<LabRun> _runFile = new(Path.Combine(folder, "run.json"));
    private readonly Dictionary<(string Type, int Level), IReadOnlyList<LabRoll>> _rolls = [];

    private ILabProgram? _program;
    private LabState _state = new();
    private IReadOnlyDictionary<string, LabRoll> _best = new Dictionary<string, LabRoll>();
    private bool _refreshing;
    private bool _again;
    private bool _collecting;
    private JobsView? _jobs;

    /// <summary>Something here is different: show it afresh.</summary>
    public event Action? Changed;

    public LabBuild? Build { get; private set; }

    /// <summary>What went wrong last, or null.</summary>
    public string? Problem { get; private set; }

    public LabSetup Setup { get; private set; } = new();

    /// <summary>What the rules say about the hero. Its Error is why it can't fight.</summary>
    public LabAnswer Answer { get; private set; } = new();

    /// <summary>The numbers of the hero it started from, with the game's own rules.</summary>
    public IReadOnlyList<LabNumber> Before { get; private set; } = [];

    public IReadOnlyList<LabPlan> Plans { get; private set; } = [];

    /// <summary>Why these setups can't be fought yet, or null.</summary>
    public string? PlansProblem { get; private set; }

    public IReadOnlyList<LabHero> Kept => _state.Heroes;

    /// <summary>The build's own heroes, and those kept here.</summary>
    public IReadOnlyList<LabHero> Heroes => [.. Build?.Guide.Heroes ?? [], .. Kept];

    /// <summary>What was fought last, or null.</summary>
    public LabRun? Run { get; private set; }

    /// <summary>Whether everything is filled in and allowed.</summary>
    public bool CanRun => Build is not null && !_refreshing && PlansProblem is null && Answer is { Error.Length: 0, Hero: not null } && Plans.Count > 0
        && Setup.Levels.Count > 0;

    public int Fights => Plans.Count * Setup.Levels.Count * Setup.Fights;

    public string Takes => LabRunner.Long(Fights, _state.SecondsAFight);

    /// <summary>Whether a time was measured, or it is only a guess.</summary>
    public bool IsTimed => _state.SecondsAFight is not null;

    /// <summary>The goals the hero doesn't meet.</summary>
    public int GoalsMissed => Setup.Goals.Count(g => (Answer.Numbers.FirstOrDefault(n => n.Id == g.Id)?.Value ?? 0) < g.Least * 0.9999f);

    /// <summary>The build and the setup of last time, if they are still there.</summary>
    public async Task ResumeAsync(CancellationToken cancellationToken)
    {
        _state = _stateFile.Load();
        Run = _runFile.Load() is { Entries.Count: > 0 } run ? run : null;
        if (_state.Build.Length > 0 && File.Exists(_state.Build))
            await OpenAsync(_state.Build, cancellationToken);
        else
            Changed?.Invoke();
    }

    /// <summary>Opens a build. What was filled in stays, as far as the build knows it. If it can't be opened, the one before stays.</summary>
    public async Task OpenAsync(string path, CancellationToken cancellationToken)
    {
        (LabBuild? build, Problem) = await LabBuild.OpenAsync(path, folder, cancellationToken);
        if (build is not null)
        {
            _program?.Dispose();
            _program = start(build.Program);
            _rolls.Clear();
            _best = new Dictionary<string, LabRoll>();
            Build = build;
            Setup = (_state.Setup ?? LabSetup.For(build.Guide)).FittedTo(build.Guide);
            _state = _state with { Build = path };
            await RefreshAsync();
        }
        Changed?.Invoke();
    }

    /// <summary>Changes what is filled in, and asks the rules about it.</summary>
    public Task ChangeAsync(Func<LabSetup, LabSetup> change)
    {
        Setup = change(Setup);
        Problem = null;
        Changed?.Invoke();
        return RefreshAsync();
    }

    public Task ChangeHeroAsync(Func<LabHero, LabHero> change) => ChangeAsync(s => s with { Hero = change(s.Hero) });

    /// <summary>Another hero to start from.</summary>
    public Task StartFromAsync(LabHero hero) => ChangeAsync(s => s with { Hero = hero, Start = hero });

    /// <summary>Everything as the build starts. Heroes kept here stay.</summary>
    public Task StartOverAsync() => Build is { } build ? ChangeAsync(_ => LabSetup.For(build.Guide)) : Task.CompletedTask;

    public async Task<bool> PasteAsync(string? text)
    {
        if (Build is not { } build)
            return false;
        (LabSetup? setup, string? problem) = LabSetup.Read(text, build.Guide);
        if (setup is not null)
            await ChangeAsync(_ => setup);
        return Say(problem);
    }

    /// <summary>What a piece of this kind and level can roll.</summary>
    public async Task<IReadOnlyList<LabRoll>> RollsAsync(string type, int level)
    {
        if (_rolls.TryGetValue((type, level), out IReadOnlyList<LabRoll>? known))
            return known;
        if (_program is not { } program)
            return [];
        LabAnswer answer = await program.AskAsync(new LabQuestion("rolls") { Type = type, Level = level }, CancellationToken.None);
        return answer.Error.Length > 0 ? [] : _rolls[(type, level)] = answer.Rolls;
    }

    /// <summary>Swaps bonuses until the hero has what the goals ask. Says how it went.</summary>
    public async Task<string> FitAsync()
    {
        if (_program is not { } program || Build is not { } build || Setup.Goals.Count == 0)
            return "Add a goal first.";
        LabSetup asked = Setup;
        LabAnswer answer = await program.AskAsync(new LabQuestion("fit") { Hero = asked.Hero, Play = Play(build.Guide, asked), Goals = asked.Goals }, CancellationToken.None);
        if (answer.Error.Length > 0 || answer.Hero is null)
            return answer.Error;
        if (Setup != asked)
            return "Something else was changed meanwhile, so the gear was left alone.";
        if (answer.Changed > 0)
            await ChangeHeroAsync(_ => answer.Hero);
        string swapped = answer.Changed switch { 0 => "Nothing had to change", 1 => "Swapped 1 bonus", var n => $"Swapped {n} bonuses" };
        return answer.Met ? swapped + ". All goals are met." : swapped + ", but this gear can't reach every goal. This is as close as it gets.";
    }

    /// <summary>Starts from the hero in a save of the game, with its spare gear to try.</summary>
    public async Task<bool> ImportAsync(string path)
    {
        if (_program is not { } program || Build is not { } build)
            return false;
        JsonElement save;
        try
        {
            using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            save = document.RootElement.Clone();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return Say("This save can't be read: " + exception.Message);
        }
        LabAnswer answer = await program.AskAsync(new LabQuestion("import") { Save = save, Play = Play(build.Guide, Setup) }, CancellationToken.None);
        if (answer.Error.Length > 0 || answer.Hero is null)
            return Say("This save can't be used: " + answer.Error);
        LabHero hero = answer.Hero with { Name = Path.GetFileNameWithoutExtension(path) };
        _state = _state with { Spares = answer.Spares };
        await StartFromAsync(hero);
        return true;
    }

    /// <summary>Keeps the hero under a name, instead of one that had it.</summary>
    public async Task<bool> KeepAsync(string name)
    {
        name = name.Trim();
        if (name.Length == 0)
            return Say("Give the hero a name first.");
        if (Build?.Guide.Heroes.Any(h => h.Name == name) == true)
            return Say("The build has a hero of that name. Choose another.");
        LabHero hero = Setup.Hero with { Name = name };
        _state = _state with { Heroes = [.. Kept.Where(h => h.Name != name), hero] };
        await ChangeAsync(s => s with { Hero = hero, Start = hero, Others = [.. s.Others.Select(o => o.Name == name ? hero : o)] });
        return true;
    }

    public Task ForgetAsync(string name)
    {
        _state = _state with { Heroes = [.. Kept.Where(h => h.Name != name)] };
        return ChangeAsync(s => s with { Others = [.. s.Others.Where(o => o.Name != name)] });
    }

    /// <summary>What could be worn in a slot instead: the other heroes' pieces, and the save's spare ones.</summary>
    public IReadOnlyList<LabTry> ToTry(string slot)
    {
        LabPiece? worn = Setup.Hero.Wears(slot);
        List<LabTry> all = [];
        void Add(string name, LabPiece? piece)
        {
            if (piece is not null && worn?.IsSame(piece) != true && all.All(t => !t.Piece.IsSame(piece)))
                all.Add(new LabTry(name, piece));
        }
        foreach (LabHero hero in Heroes)
            Add($"{hero.Name}: {slot}", hero.Wears(slot));
        foreach (LabPiece spare in _state.Spares.Where(s => Build?.Guide.Item(s.Type)?.Slots.Contains(slot) == true))
            Add($"Spare: {Describe(spare)}", spare with { Slot = slot });
        return all;
    }

    /// <summary>A piece in a few words.</summary>
    public string Describe(LabPiece piece)
    {
        LabGuide? guide = Build?.Guide;
        string power = guide?.Powers.FirstOrDefault(p => p.Id == piece.Power)?.Name ?? "";
        string what = power.Length > 0 ? power : string.Join(", ", piece.Bonuses.Take(2).Select(b => guide?.Bonus(b.Stat)?.Name ?? b.Stat));
        return $"{piece.Rarity} {piece.Type} {piece.Level}" + (what.Length > 0 ? ", " + what : "");
    }

    /// <summary>Sends the setups to the Mac.</summary>
    public async Task<bool> StartAsync(AgentClient client, ModuleDescription module, Action<string> say, CancellationToken cancellationToken)
    {
        if (Build is not { } build || !CanRun)
            return false;
        return Take(await runner.StartAsync(client, module, build, Setup, Plans, say, cancellationToken));
    }

    public async Task<bool> MoreAsync(AgentClient client, ModuleDescription module, Action<string> say, CancellationToken cancellationToken)
    {
        if (Build is not { } build || Run is not { IsDone: true } run)
            return false;
        if (run.Build != build.Title)
            return Say($"These fights were with {run.Build}. Open that build again to add to them.");
        return Take(await runner.MoreAsync(client, module, build, run, say, cancellationToken));
    }

    public async Task StopAsync()
    {
        if (Run is { } run)
            Say(await runner.StopAsync(run));
    }

    /// <summary>Takes in what has finished on the Mac.</summary>
    public async Task CollectAsync(AgentClient client, JobsView jobs, CancellationToken cancellationToken)
    {
        // Jobs change while the last ones are still being fetched. Only the newest list matters, and it must not be missed.
        _jobs = jobs;
        if (_collecting)
            return;
        _collecting = true;
        try
        {
            while (_jobs is { } newest)
            {
                _jobs = null;
                // The words a result is read with are the build's. Until it is open they wait: the Mac keeps them.
                if (Build is not { } build || Run is not { IsDone: false } run)
                    return;
                LabRun collected = await runner.CollectAsync(client, newest, run, build.Guide, cancellationToken);
                if (collected == run || Run != run)
                    continue;
                Run = collected;
                _state = _state with { SecondsAFight = collected.SecondsAFight ?? _state.SecondsAFight };
                Say(_runFile.Save(collected) ?? _stateFile.Save(_state));
            }
        }
        finally
        {
            _collecting = false;
        }
    }

    public void Dispose() => _program?.Dispose();

    private bool Take(LabSent sent)
    {
        if (sent.Run is not null)
        {
            Run = sent.Run;
            return Say(sent.Problem ?? _runFile.Save(sent.Run)) || sent.Problem is null;
        }
        return Say(sent.Problem);
    }

    /// <summary>Shows a problem, or clears the last one. Returns whether there was none.</summary>
    private bool Say(string? problem)
    {
        Problem = problem;
        Changed?.Invoke();
        return problem is null;
    }

    /// <summary>
    /// Asks the rules about what is filled in now. While someone drags a slider only the newest matters: the ones between are
    /// skipped, and never overtake it.
    /// </summary>
    private async Task RefreshAsync()
    {
        _again = true;
        if (_refreshing)
            return;
        _refreshing = true;
        try
        {
            while (_again && _program is { } program && Build is { } build)
            {
                _again = false;
                LabSetup setup = Setup;
                LabGuide guide = build.Guide;
                LabAnswer answer = await program.AskAsync(new LabQuestion("sheet") { Hero = setup.Hero, Play = Play(guide, setup) }, CancellationToken.None);
                LabAnswer before = await program.AskAsync(
                    new LabQuestion("sheet") { Hero = setup.Start, Play = Play(guide, setup with { Rules = new Dictionary<string, int>() }) }, CancellationToken.None);
                if (setup.Ask == LabAsk.Worth || _best.Count == 0)
                    _best = await LabPlans.RollsAsync(program, guide, setup.Hero, CancellationToken.None);
                if (program != _program)
                    _again = true; // another build was opened meanwhile
                if (_again)
                    continue;
                (Answer, Before) = (answer, before.Numbers);
                (Plans, PlansProblem) = LabPlans.Make(guide, setup, _best, answer.Numbers);
            }
        }
        finally
        {
            _refreshing = false;
        }
        _state = _state with { Setup = Setup };
        Problem ??= _stateFile.Save(_state);
        Changed?.Invoke();
    }

    /// <summary>The words the numbers depend on: the first level chosen, and the rules.</summary>
    private static string Play(LabGuide guide, LabSetup setup) =>
        LabPlans.Words(guide, setup, new LabPlan("", setup.Hero, setup.Rules), setup.Levels.Count > 0 ? setup.Levels[0] : guide.Level.Usual);
}
