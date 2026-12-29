using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.Client.Lab;
using Modelr.Core.Api;

namespace Modelr.App.ViewModels.Lab;

/// <summary>What to try in one slot.</summary>
public sealed record LabTrySlot(string Slot, IReadOnlyList<LabChip> Pieces);

/// <summary>What a question needs besides the hero: pieces, bonuses, a number or other heroes.</summary>
public sealed partial class LabQuestionViewModel : ObservableObject
{
    private readonly LabSession _session;

    /// <summary>What the chips were made from, to make them again only when that is different.</summary>
    private string _triesFor = "";
    private string _heroesFor = "";
    private LabGuide? _bonusesFor;

    public LabQuestionViewModel(LabSession session)
    {
        _session = session;
        Number = new(choice => _ = session.ChangeAsync(s => s with { Step = StepOf(choice.Id) }));
        From = new(1, value => Step(s => s with { From = value }));
        To = new(1, value => Step(s => s with { To = value }));
        Steps = new(0, value => Step(s => s with { Steps = (int)value - 1 }));
    }

    [ObservableProperty]
    public partial bool IsBest { get; private set; }

    [ObservableProperty]
    public partial bool IsWorth { get; private set; }

    [ObservableProperty]
    public partial bool IsStep { get; private set; }

    [ObservableProperty]
    public partial bool IsCompare { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<LabTrySlot> Tries { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LabChip> Bonuses { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LabChip> Heroes { get; private set; } = [];

    /// <summary>What to step through: the rules, and the hero's numbers in percent.</summary>
    public LabPick<LabChoice> Number { get; }

    public LabNumberField From { get; }

    public LabNumberField To { get; }

    /// <summary>How many values in all, both ends included.</summary>
    public LabNumberField Steps { get; }

    public void Show()
    {
        if (_session.Build?.Guide is not { } guide)
            return;
        LabSetup setup = _session.Setup;
        (IsBest, IsWorth, IsStep, IsCompare) = (setup.Ask == LabAsk.Best, setup.Ask == LabAsk.Worth, setup.Ask == LabAsk.Step, setup.Ask == LabAsk.Compare);
        if (IsBest)
            ShowTries(guide, setup);
        if (IsWorth)
            ShowBonuses(guide, setup);
        if (IsStep)
            ShowStep(guide, setup);
        if (IsCompare)
            ShowHeroes(setup);
    }

    private void ShowTries(LabGuide guide, LabSetup setup)
    {
        (string Slot, IReadOnlyList<LabTry> All)[] all = [.. guide.Slots.Select(s => (s, _session.ToTry(s))).Where(s => s.Item2.Count > 0)];
        string made = string.Join('\n', all.SelectMany(s => s.All.Select(t => s.Slot + t.Name + _session.Describe(t.Piece))));
        if (made != _triesFor)
        {
            _triesFor = made;
            Tries = [.. all.Select(s => new LabTrySlot(s.Slot, [.. s.All.Select(t => new LabChip(s.Slot + t.Name, Short(t.Name, s.Slot), on => Try(t, on)) { Detail = _session.Describe(t.Piece) })]))];
        }
        foreach ((LabChip chip, LabTry piece) in Tries.SelectMany(t => t.Pieces).Zip(all.SelectMany(s => s.All)))
            chip.Show(setup.Tries.Any(t => t.Piece.IsSame(piece.Piece)));
    }

    /// <summary>The slot is already beside it.</summary>
    private static string Short(string name, string slot) => name.EndsWith(": " + slot, StringComparison.Ordinal) ? name[..^(slot.Length + 2)] : name;

    private void Try(LabTry piece, bool on) => _ = _session.ChangeAsync(s => s with
    {
        Tries = on ? [.. s.Tries, piece] : [.. s.Tries.Where(t => !t.Piece.IsSame(piece.Piece))],
    });

    private void ShowBonuses(LabGuide guide, LabSetup setup)
    {
        if (_bonusesFor != guide)
        {
            _bonusesFor = guide;
            Bonuses = [.. guide.Bonuses.Select(b => new LabChip(b.Id, b.Name, on => _ = _session.ChangeAsync(s => s with
            {
                Bonuses = on ? [.. s.Bonuses, b.Id] : [.. s.Bonuses.Where(id => id != b.Id)],
            })))];
        }
        foreach (LabChip chip in Bonuses)
            chip.Show(setup.Bonuses.Contains(chip.Id));
    }

    private void ShowHeroes(LabSetup setup)
    {
        LabHero[] others = [.. _session.Heroes.Where(h => h.Name != setup.Hero.Name)];
        string made = string.Join('\n', others.Select(h => h.Name));
        if (made != _heroesFor)
        {
            _heroesFor = made;
            Heroes = [.. others.Select(h => new LabChip(h.Name, h.Name, on => _ = _session.ChangeAsync(s => s with
            {
                Others = on ? [.. s.Others, _session.Heroes.First(o => o.Name == h.Name)] : [.. s.Others.Where(o => o.Name != h.Name)],
            })))];
        }
        foreach (LabChip chip in Heroes)
            chip.Show(setup.Others.Any(o => o.Name == chip.Id));
    }

    private void ShowStep(LabGuide guide, LabSetup setup)
    {
        // Of the hero's numbers, those in percent: the others are multiplied by more, so one couldn't be set to a value.
        LabChoice[] all =
        [
            .. guide.Rules.Select(r => new LabChoice("rule " + r.Word, r.Name)),
            .. _session.Answer.Numbers.Where(n => n.Percent && guide.Bonus(n.Id) is { Flat: false }).Select(n => new LabChoice("bonus " + n.Id, n.Name)),
        ];
        Number.Show(all, all.FirstOrDefault(c => setup.Step is { } step && c.Id == (step.IsRule ? "rule " : "bonus ") + step.Id));
        if (setup.Step is not { } now)
            return;
        LabWord? rule = now.IsRule ? guide.Rules.FirstOrDefault(r => r.Word == now.Id) : null;
        (double least, double most) = rule is not null ? (rule.Least, rule.Most) : (0, guide.Bonus(now.Id) is { Most: > 0 } bonus ? bonus.Most : 1000);
        From.Show(now.From, least, most);
        To.Show(now.To, least, most);
        Steps.Show(now.Steps + 1, 2, LabSetup.MostSteps + 1);
    }

    private LabStep StepOf(string id)
    {
        string name = id[(id.IndexOf(' ') + 1)..];
        if (id.StartsWith("rule ", StringComparison.Ordinal))
            return LabSetup.StepOf(_session.Build!.Guide.Rules.First(r => r.Word == name));
        double now = Math.Ceiling(_session.Answer.Numbers.First(n => n.Id == name).Value), most = _session.Build!.Guide.Bonus(name)!.Most;
        return new(false, name, now, most > 0 ? Math.Min(most, now + 40) : now + 40, 4);
    }

    private void Step(Func<LabStep, LabStep> change) => _ = _session.ChangeAsync(s => s.Step is { } step ? s with { Step = change(step) } : s);
}

/// <summary>One of the fight's choices, such as who plays.</summary>
public sealed partial class LabWordViewModel : ObservableObject
{
    private const string Out = "";
    private readonly LabWord _word;

    public LabWordViewModel(LabSession session, LabWord word)
    {
        _word = word;
        void Put(int? value) => _ = session.ChangeAsync(s =>
        {
            Dictionary<string, int> fight = new(s.Fight);
            if (value is { } chosen)
                fight[word.Word] = chosen;
            else
                fight.Remove(word.Word);
            return s with { Fight = fight };
        });
        Pick = new(choice => Put(choice.Id == Out ? null : int.Parse(choice.Id, CultureInfo.InvariantCulture)));
        Value = new(0, value => Put((int)value));
    }

    public string Word => _word.Word;

    public string Name => _word.Name;

    public string About => _word.About;

    public bool HasOptions => _word.Options.Count > 0;

    public LabPick<LabChoice> Pick { get; }

    public LabNumberField Value { get; }

    public void Show(LabSetup setup)
    {
        int? chosen = setup.Fight.TryGetValue(_word.Word, out int value) ? value : _word.Without.Length > 0 ? null : _word.Usual;
        LabChoice[] all = [.. _word.Options.Select(o => new LabChoice(o.Value.ToString(CultureInfo.InvariantCulture), o.Name))];
        if (_word.Without.Length > 0)
            all = [new LabChoice(Out, _word.Without), .. all];
        Pick.Show(all, all.FirstOrDefault(c => c.Id == (chosen?.ToString(CultureInfo.InvariantCulture) ?? Out)));
        Value.Show(chosen ?? _word.Usual, _word.Least, _word.Most);
    }
}

/// <summary>Where it is fought, how often, and by whom.</summary>
public sealed partial class LabFightsViewModel(LabSession session) : ObservableObject
{
    private LabGuide? _shown;

    [ObservableProperty]
    public partial string LevelName { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<LabChip> Levels { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddLevelCommand), nameof(OnlyLevelCommand))]
    public partial string TypedLevel { get; set; } = "";

    /// <summary>What can be typed.</summary>
    [ObservableProperty]
    public partial string LevelHint { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<LabChip> Amounts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LabWordViewModel> Words { get; private set; } = [];

    [ObservableProperty]
    public partial string ClockText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasClock { get; private set; }

    public bool OnTime
    {
        get => session.Setup.OnTime;
        set
        {
            if (value != session.Setup.OnTime)
                _ = session.ChangeAsync(s => s with { OnTime = value });
        }
    }

    private int? Typed => session.Build is { } build && int.TryParse(TypedLevel.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int level)
        && LabSetup.Takes(build.Guide.Level, level) ? level : null;

    private bool HasTyped => Typed is not null;

    [RelayCommand(CanExecute = nameof(HasTyped))]
    private void AddLevel() => UseTyped(level => [.. session.Setup.Levels, level]);

    [RelayCommand(CanExecute = nameof(HasTyped))]
    private void OnlyLevel() => UseTyped(level => [level]);

    private void UseTyped(Func<int, IEnumerable<int>> levels)
    {
        if (Typed is not { } level)
            return;
        TypedLevel = "";
        Put(levels(level));
    }

    private void Put(IEnumerable<int> levels)
    {
        int[] next = [.. levels.Distinct().Order()];
        if (next.Length <= LabSetup.MostLevels)
            _ = session.ChangeAsync(s => s with { Levels = next });
    }

    public void Show()
    {
        if (session.Build?.Guide is not { } guide)
            return;
        LabSetup setup = session.Setup;
        LevelName = guide.Level.Name;
        LevelHint = $"{guide.Level.Least} to {guide.Level.Most}";
        string[] levels = [.. guide.Level.Favorites.Concat(setup.Levels).Distinct().Order().Select(l => l.ToString(CultureInfo.InvariantCulture))];
        if (!Levels.Select(l => l.Text).SequenceEqual(levels))
        {
            Levels = [.. levels.Select(text => new LabChip(text, text, on =>
            {
                int level = int.Parse(text, CultureInfo.InvariantCulture);
                Put(on ? session.Setup.Levels.Append(level) : session.Setup.Levels.Where(l => l != level));
            }))];
        }
        foreach (LabChip chip in Levels)
            chip.Show(setup.Levels.Contains(int.Parse(chip.Id, CultureInfo.InvariantCulture)));
        if (Amounts.Count == 0)
        {
            Amounts = [.. LabSetup.Amounts.Select(a => new LabChip(a.Fights.ToString(CultureInfo.InvariantCulture), $"{a.Fights}, {a.For}",
                on => _ = session.ChangeAsync(s => s with { Fights = a.Fights })))];
        }
        foreach (LabChip chip in Amounts)
            chip.Show(chip.Id == setup.Fights.ToString(CultureInfo.InvariantCulture));
        if (_shown != guide)
        {
            _shown = guide;
            Words = [.. guide.Fight.Skip(1).Select(w => new LabWordViewModel(session, w))];
        }
        foreach (LabWordViewModel word in Words)
            word.Show(setup);
        HasClock = guide.ClockMinutes > 0;
        ClockText = string.Create(CultureInfo.InvariantCulture, $"A win only counts within the game's {guide.ClockMinutes:0.#} minutes");
        OnPropertyChanged(nameof(OnTime));
    }
}

/// <summary>One line of a table of results.</summary>
public sealed record LabResultRow(string Name, bool HasScore, string Problem, double Rate, double Low, double High, bool IsFirst)
{
    public string Won { get; init; } = "";

    public string CouldBe { get; init; } = "";

    public string Died { get; init; } = "";

    public string Slow { get; init; } = "";

    public string Takes { get; init; } = "";

    public string Verdict { get; init; } = "";

    public bool IsBetter { get; init; }

    public bool IsWorse { get; init; }

    public static LabResultRow Of(LabRun run, LabEntry entry)
    {
        LabScore score = entry.Score;
        (double low, double high) = score.Range();
        if (score.Fights == 0)
            return new(entry.Name, false, entry.Problem ?? "waiting", 0, 0, 0, entry.IsFirst);
        LabVerdict verdict = run.Against(entry);
        return new(entry.Name, true, "", score.Rate, low, high, entry.IsFirst)
        {
            Won = LabScore.Percent(score.Rate),
            CouldBe = $"{score.Won} of {score.Fights} fights. It could really be from {LabScore.Percent(low)} to {LabScore.Percent(high)}."
                + (score.Broken > 0 ? $" {score.Broken} more didn't work." : ""),
            Died = LabScore.Percent((double)score.Died / score.Fights),
            Slow = LabScore.Percent((double)score.Slow / score.Fights),
            Takes = score.Average.ToString("0.0", CultureInfo.InvariantCulture) + " min",
            Verdict = run.Verdict(entry),
            IsBetter = verdict == LabVerdict.Better,
            IsWorse = verdict == LabVerdict.Worse,
        };
    }
}

public sealed record LabResultTable(string Title, IReadOnlyList<LabResultRow> Rows, string More);

/// <summary>A point on a line of the chart, and how far off it can be.</summary>
public sealed record LabPoint(double X, string Name, double Rate, double Low, double High);

public sealed record LabLine(string Name, IReadOnlyList<LabPoint> Points);

/// <summary>What the fights came to.</summary>
public sealed partial class LabResultsViewModel : ObservableObject
{
    /// <summary>A longer table is only its best.</summary>
    private const int MostRows = 25;

    private const int MostLines = 4;

    private LabRun? _run;

    [ObservableProperty]
    public partial string InShort { get; private set; } = "";

    [ObservableProperty]
    public partial string About { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>From 0 to 100.</summary>
    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<LabResultTable> Tables { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LabLine> Lines { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasLines { get; private set; }

    [ObservableProperty]
    public partial string ChartTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string Margin { get; private set; } = "";

    public void Show(LabRun run)
    {
        if (run == _run)
            return;
        _run = run;
        InShort = run.InShort();
        About = $"{run.Build}, {run.Fights} fights for each setup, {run.StartedUtc.ToLocalTime().ToString("MMMM d, h:mm tt", CultureInfo.InvariantCulture)}";
        IsRunning = !run.IsDone;
        ShowJobs(0);
        Tables = [.. run.Levels.Select(level =>
        {
            IReadOnlyList<LabEntry> all = run.Ordered(level);
            return new LabResultTable($"{run.LevelName} {level.Key}", [.. all.Take(MostRows).Select(e => LabResultRow.Of(run, e))],
                all.Count > MostRows ? $"The best {MostRows} of {all.Count}. Copy the results to get all of them." : "");
        })];
        IGrouping<int, LabEntry>[] levels = [.. run.Levels];
        // Four lines are what can be told apart. From the easiest to the hardest, the ends always among them.
        int lines = Math.Min(MostLines, levels.Length);
        Lines = run.Ask != LabAsk.Step ? [] : [.. Enumerable.Range(0, lines).Select(i => levels[lines == 1 ? 0 : i * (levels.Length - 1) / (lines - 1)])
            .Select(l => new LabLine($"{run.LevelName} {l.Key}", [.. l.Where(e => e.X is not null && e.Score.Fights > 0).Select(e =>
            {
                (double low, double high) = e.Score.Range();
                return new LabPoint(e.X!.Value, e.Name, e.Score.Rate, low, high);
            })])).Where(l => l.Points.Count > 0)];
        HasLines = Lines.Any(l => l.Points.Count > 1);
        ChartTitle = $"Won{(run.Clock > 0 ? " in time" : "")}, by {run.Stepped}";
        Margin = $"The thin line over each bar shows how far off a number can be with {run.Fights} fights.";
    }

    /// <summary>How far the job is that is being fought.</summary>
    public void ShowProgress(JobsView jobs)
    {
        if (_run is { IsDone: false } run && jobs.AllRunning.FirstOrDefault(r => run.Jobs.Any(j => j.Id == r.Job.Id)) is { } running)
            ShowJobs(running.Percent ?? 0);
    }

    private void ShowJobs(int part)
    {
        int all = _run!.Jobs.Count(), done = _run.Jobs.Count(j => !j.IsOpen);
        Percent = all == 0 ? 0 : (done * 100.0 + part) / all;
        Progress = $"{done} of {all} jobs are done.";
    }
}
