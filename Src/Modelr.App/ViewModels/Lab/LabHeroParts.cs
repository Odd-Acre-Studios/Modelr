using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.Client.Lab;

namespace Modelr.App.ViewModels.Lab;

/// <summary>One slot of the hero, in the list beside the piece.</summary>
public sealed partial class LabSlotViewModel(string slot, Action<string> choose) : ObservableObject
{
    public string Slot => slot;

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string About { get; private set; } = "";

    [ObservableProperty]
    public partial string Color { get; private set; } = "#A3A19C";

    [ObservableProperty]
    public partial bool IsChosen { get; private set; }

    [RelayCommand]
    private void Choose() => choose(slot);

    public void Show(LabGuide guide, LabPiece? piece, bool chosen)
    {
        IsChosen = chosen;
        string power = guide.Powers.FirstOrDefault(p => p.Id == piece?.Power)?.Name ?? "";
        Title = piece is null ? "Nothing" : power.Length > 0 ? power : $"{piece.Rarity} {piece.Type}";
        Color = guide.Rarity(piece?.Rarity ?? "")?.Color ?? "#A3A19C";
        About = piece is null ? "" : string.Join(", ", piece.Bonuses.Select(b => guide.Bonus(b.Stat)?.Name ?? b.Stat));
    }
}

/// <summary>One bonus of a piece: which, and how well it rolled.</summary>
public sealed partial class LabBonusViewModel : ObservableObject
{
    private readonly LabGearViewModel _gear;
    private readonly int _place;

    public LabBonusViewModel(LabGearViewModel gear, int place)
    {
        (_gear, _place) = (gear, place);
        Kind = new(kind => gear.Put(place, kind.Id));
        Value = new(1, value => gear.Put(place, (float)value));
    }

    public LabPick<LabChoice> Kind { get; }

    public LabNumberField Value { get; }

    [ObservableProperty]
    public partial string Range { get; private set; } = "";

    [RelayCommand]
    private void Remove() => _gear.Take(_place);

    public void Show(LabGuide guide, LabPiece piece, IReadOnlyList<LabRoll> rolls)
    {
        LabBonus bonus = piece.Bonuses[_place];
        LabChoice[] free = [.. LabEdits.Free(guide, piece, bonus.Stat).Select(b => new LabChoice(b.Id, b.Name))];
        LabChoice own = free.FirstOrDefault(c => c.Id == bonus.Stat) ?? new(bonus.Stat, guide.Bonus(bonus.Stat)?.Name ?? bonus.Stat);
        Kind.Show(free.Contains(own) ? free : [own, .. free], own);
        LabRoll roll = rolls.FirstOrDefault(r => r.Id == bonus.Stat) ?? new(bonus.Stat, bonus.Value, bonus.Value);
        // A real piece can be a little outside: it was made by an older game.
        Value.Show(bonus.Value, Math.Min(roll.Worst, bonus.Value), Math.Max(roll.Best, bonus.Value));
        bool flat = guide.Bonus(bonus.Stat)?.Flat == true;
        Range = $"{LabPlans.Show(roll.Worst, flat)} to {LabPlans.Show(roll.Best, flat)}";
    }
}

/// <summary>What the hero wears, one piece at a time.</summary>
public sealed partial class LabGearViewModel : ObservableObject
{
    private readonly LabSession _session;
    private IReadOnlyList<LabRoll> _rolls = [];
    private string _slot = "";

    public LabGearViewModel(LabSession session)
    {
        _session = session;
        Type = new(t => Edit(p => LabEdits.OfType(Guide, p, t.Id)));
        Rarity = new(r => Edit(p => LabEdits.OfRarity(Guide, p, r.Id)));
        Power = new(w => Edit(p => p with { Power = w.Id }));
        Level = new(0, value => _ = LevelAsync((int)value));
        Upgrade = new(0, value => Edit(p => p with { Upgrade = (int)value }));
        Roll = new(0, value => Edit(p => p with { Roll = (float)(value / 100) }));
    }

    public ObservableCollection<LabSlotViewModel> Slots { get; } = [];

    public ObservableCollection<LabBonusViewModel> Bonuses { get; } = [];

    public LabPick<LabChoice> Type { get; }

    public LabPick<LabChoice> Rarity { get; }

    public LabPick<LabChoice> Power { get; }

    public LabNumberField Level { get; }

    public LabNumberField Upgrade { get; }

    /// <summary>The piece's own number, in percent of the usual one.</summary>
    public LabNumberField Roll { get; }

    [ObservableProperty]
    public partial string PowerText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasPower { get; private set; }

    [ObservableProperty]
    public partial bool HasPiece { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddBonusCommand))]
    public partial bool HasRoom { get; private set; }

    private LabGuide Guide => _session.Build!.Guide;

    private LabPiece? Piece => _session.Setup.Hero.Wears(_slot);

    [RelayCommand(CanExecute = nameof(HasRoom))]
    private void AddBonus() => Edit(p => LabEdits.Free(Guide, p) is [var first, ..] && _rolls.FirstOrDefault(r => r.Id == first.Id) is { } roll
        ? p with { Bonuses = [.. p.Bonuses, new LabBonus(first.Id, LabEdits.At(roll, 0.5))] } : p);

    internal void Take(int place) => Edit(p => p with { Bonuses = [.. p.Bonuses.Where((_, i) => i != place)] });

    /// <summary>Another bonus there, as well rolled as the one before.</summary>
    internal void Put(int place, string bonus) => Change(place, b =>
    {
        double quality = _rolls.FirstOrDefault(r => r.Id == b.Stat) is { } old ? LabEdits.Quality(old, b.Value) : 0.5;
        return _rolls.FirstOrDefault(r => r.Id == bonus) is { } roll ? new LabBonus(bonus, LabEdits.At(roll, quality)) : b;
    });

    internal void Put(int place, float value) => Change(place, b => b with { Value = value });

    private void Change(int place, Func<LabBonus, LabBonus> change) => Edit(p => p with { Bonuses = [.. p.Bonuses.Select((b, i) => i == place ? change(b) : b)] });

    private void Edit(Func<LabPiece, LabPiece> change)
    {
        if (Piece is { } piece)
            _ = _session.ChangeHeroAsync(h => h.Wearing(change(piece)));
    }

    private async Task LevelAsync(int level)
    {
        if (Piece is not { } piece)
            return;
        IReadOnlyList<LabRoll> before = await _session.RollsAsync(piece.Type, piece.Level), after = await _session.RollsAsync(piece.Type, level);
        // The slider may have moved on, or another piece been chosen.
        if (Piece == piece && (int)Level.Value == level)
            Edit(p => LabEdits.OfLevel(p, level, before, after));
    }

    private void Choose(string slot)
    {
        _slot = slot;
        Show();
    }

    public void Show()
    {
        if (_session.Build is null)
            return;
        LabGuide guide = Guide;
        if (!guide.Slots.Contains(_slot))
            _slot = guide.Slots[0];
        if (!Slots.Select(s => s.Slot).SequenceEqual(guide.Slots))
        {
            Slots.Clear();
            foreach (string slot in guide.Slots)
                Slots.Add(new LabSlotViewModel(slot, Choose));
        }
        foreach (LabSlotViewModel slot in Slots)
            slot.Show(guide, _session.Setup.Hero.Wears(slot.Slot), slot.Slot == _slot);
        HasPiece = Piece is not null;
        if (Piece is { } piece)
            _ = ShowAsync(guide, piece);
    }

    private async Task ShowAsync(LabGuide guide, LabPiece piece)
    {
        IReadOnlyList<LabRoll> rolls = await _session.RollsAsync(piece.Type, piece.Level);
        if (Piece != piece || _session.Build?.Guide != guide)
            return; // changed since: that one is shown by its own turn
        _rolls = rolls;
        LabChoice[] types = [.. guide.Items.Where(i => i.Slots.Contains(piece.Slot)).Select(i => new LabChoice(i.Id, i.Id))];
        Type.Show(types, types.FirstOrDefault(t => t.Id == piece.Type));
        LabChoice[] rarities = [.. guide.Rarities.Select(r => new LabChoice(r.Id, $"{r.Id}, {r.Bonuses} bonuses") { Color = r.Color })];
        Rarity.Show(rarities, rarities.FirstOrDefault(r => r.Id == piece.Rarity));
        LabChoice[] powers = [new("", "None"), .. guide.Powers.Where(p => guide.Item(piece.Type)?.Powers.Contains(p.Id) == true).Select(p => new LabChoice(p.Id, p.Name))];
        Power.Show(powers, powers.FirstOrDefault(p => p.Id == piece.Power));
        HasPower = guide.Rarity(piece.Rarity)?.Power == true && powers.Length > 1;
        PowerText = guide.Powers.FirstOrDefault(p => p.Id == piece.Power)?.Text ?? "";
        Level.Show(piece.Level, 1, 200);
        Upgrade.Show(piece.Upgrade, 0, guide.MostUpgrades);
        Roll.Show(piece.Roll * 100, 50, 150);
        Bonuses.Fit(piece.Bonuses.Count, i => new LabBonusViewModel(this, i));
        foreach (LabBonusViewModel bonus in Bonuses)
            bonus.Show(guide, piece, rolls);
        HasRoom = LabEdits.HasRoom(guide, piece);
    }
}

/// <summary>One thing the hero must have.</summary>
public sealed partial class LabGoalViewModel : ObservableObject
{
    private readonly LabGoalsViewModel _goals;
    private readonly int _place;

    public LabGoalViewModel(LabGoalsViewModel goals, int place)
    {
        (_goals, _place) = (goals, place);
        Number = new(n => goals.Put(place, g => g with { Id = n.Id }));
        Least = new(1, value => goals.Put(place, g => g with { Least = (float)value }));
    }

    public LabPick<LabChoice> Number { get; }

    public LabNumberField Least { get; }

    [ObservableProperty]
    public partial string Now { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsMet { get; private set; }

    [RelayCommand]
    private void Remove() => _goals.Take(_place);

    public void Show(LabGoal goal, IReadOnlyList<LabNumber> numbers)
    {
        LabChoice[] all = [.. numbers.Select(n => new LabChoice(n.Id, n.Name))];
        Number.Show(all, all.FirstOrDefault(n => n.Id == goal.Id));
        Least.Show(goal.Least, 0, 1e12);
        LabNumber? now = numbers.FirstOrDefault(n => n.Id == goal.Id);
        IsMet = now?.Value >= goal.Least * 0.9999f;
        Now = now is null ? "" : (IsMet ? "met, now " : "not met, now ") + LabPlans.Show(now.Value, !now.Percent);
    }
}

/// <summary>What the hero must have at least, and swapping bonuses until it does.</summary>
public sealed partial class LabGoalsViewModel(LabSession session) : ObservableObject
{
    public ObservableCollection<LabGoalViewModel> Goals { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FitCommand))]
    public partial bool HasGoals { get; private set; }

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial string Example { get; private set; } = "";

    [RelayCommand]
    private void Add()
    {
        LabNumber? next = session.Answer.Numbers.FirstOrDefault(n => session.Setup.Goals.All(g => g.Id != n.Id));
        if (next is not null)
            Change([.. session.Setup.Goals, new LabGoal(next.Id, next.Value)]);
    }

    /// <summary>A little more of the first two numbers in percent and in full: enough to see what it does.</summary>
    [RelayCommand]
    private void TryExample() => Change([.. Examples()]);

    [RelayCommand(CanExecute = nameof(HasGoals))]
    private async Task Fit() => Message = await session.FitAsync();

    internal void Take(int place) => Change([.. session.Setup.Goals.Where((_, i) => i != place)]);

    internal void Put(int place, Func<LabGoal, LabGoal> change) => Change([.. session.Setup.Goals.Select((g, i) => i == place ? change(g) : g)]);

    public void Show()
    {
        IReadOnlyList<LabGoal> goals = session.Setup.Goals;
        HasGoals = goals.Count > 0;
        Goals.Fit(goals.Count, i => new LabGoalViewModel(this, i));
        foreach ((int i, LabGoalViewModel goal) in Goals.Index())
            goal.Show(goals[i], session.Answer.Numbers);
        Example = string.Join(", ", Examples().Select(g => session.Answer.Numbers.First(n => n.Id == g.Id) is var n ? $"{LabPlans.Show(g.Least, !n.Percent)} {n.Name}" : ""));
    }

    private IEnumerable<LabGoal> Examples()
    {
        LabNumber[] main = [.. session.Answer.Numbers.Where(n => n.Main && n.Value > 0)];
        // Not the very first number: it is what everything adds up to, and has no bonus of its own.
        LabNumber?[] two = [main.FirstOrDefault(n => n.Percent), main.Skip(1).FirstOrDefault(n => !n.Percent)];
        return two.OfType<LabNumber>().Select(n => new LabGoal(n.Id, n.Percent ? MathF.Round(n.Value * 1.2f) : Rounded(n.Value * 1.1f)));
    }

    /// <summary>To two digits: 20,900,000 is easier to read as 21M.</summary>
    private static float Rounded(float value)
    {
        double unit = Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(value)) - 1));
        return (float)(Math.Round(value / unit) * unit);
    }

    private void Change(IReadOnlyList<LabGoal> goals)
    {
        Message = "";
        _ = session.ChangeAsync(s => s with { Goals = goals });
    }
}

/// <summary>A talent as the tree draws it.</summary>
public sealed record LabTalentView(LabTalentKind Kind, int Points, bool CanLearn)
{
    public bool IsFull => Points >= Kind.Most;
}

/// <summary>The tree: a click adds a point, a right click takes one back.</summary>
public sealed partial class LabTalentsViewModel : ObservableObject
{
    private readonly LabSession _session;

    public LabTalentsViewModel(LabSession session)
    {
        _session = session;
        From = new(choice =>
        {
            if (session.Heroes.FirstOrDefault(h => h.Name == choice.Id) is { } hero)
                _ = session.ChangeHeroAsync(h => h with { Talents = hero.Talents });
        });
    }

    /// <summary>Whose talents to take over.</summary>
    public LabPick<LabChoice> From { get; }

    [ObservableProperty]
    public partial IReadOnlyList<LabTalentView> Talents { get; private set; } = [];

    [ObservableProperty]
    public partial string Left { get; private set; } = "";

    /// <summary>The talent under the pointer, in words.</summary>
    [ObservableProperty]
    public partial string About { get; private set; } = Hint;

    private const string Hint = "Click to add a point. Right-click to take one back.";

    [RelayCommand]
    private void ClearTalents() => _ = _session.ChangeHeroAsync(h => h with { Talents = [] });

    public void Learn(string talent)
    {
        if (_session.Build is { } build && _session.Answer.TalentPoints > 0)
            _ = _session.ChangeHeroAsync(h => LabEdits.Learn(build.Guide, h, talent));
    }

    public void Unlearn(string talent)
    {
        if (_session.Build is { } build)
            _ = _session.ChangeHeroAsync(h => LabEdits.Unlearn(build.Guide, h, talent));
    }

    public void Point(string? talent)
    {
        LabTalentView? at = Talents.FirstOrDefault(t => t.Kind.Name == talent);
        About = at is null ? Hint : $"{at.Kind.Name}, {at.Points} of {at.Kind.Most}. {at.Kind.Text}"
            + (at.Kind.Price.Length > 0 ? " " + at.Kind.Price : "") + (at.Kind.Rival.Length > 0 ? $" Not together with {at.Kind.Rival}." : "")
            + (at.Kind.Needs.Count > 0 ? $" Needs all of {string.Join(" and ", at.Kind.Needs)}." : "");
    }

    public void Show()
    {
        if (_session.Build?.Guide is not { } guide)
            return;
        LabHero hero = _session.Setup.Hero;
        LabTalentView[] talents = [.. guide.Talents.Select(t => new LabTalentView(t, hero.PointsIn(t.Name), LabEdits.CanLearn(guide, hero, t.Name)))];
        if (!Talents.SequenceEqual(talents))
            Talents = talents;
        LabChoice[] heroes = [.. _session.Heroes.Select(h => new LabChoice(h.Name, h.Name))];
        From.Show(heroes, heroes.FirstOrDefault(c => _session.Heroes.First(h => h.Name == c.Id).Talents.SequenceEqual(hero.Talents)));
        if (_session.Answer.Error.Length == 0)
            Left = _session.Answer.TalentPoints == 1 ? "1 point left" : $"{_session.Answer.TalentPoints} points left";
    }
}

/// <summary>What is on one of the hero's keys.</summary>
public sealed partial class LabSkillViewModel : ObservableObject
{
    private readonly LabSession _session;
    private readonly int _key;

    public LabSkillViewModel(LabSession session, int key)
    {
        (_session, _key) = (session, key);
        Skill = new(s => Put(s.Id, null));
        Rank = new(0, value => Put(null, (int)value));
    }

    public string Name => $"Key {_key + 1}";

    public LabPick<LabChoice> Skill { get; }

    public LabNumberField Rank { get; }

    [ObservableProperty]
    public partial string About { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasSkill { get; private set; }

    public void Show(LabGuide guide)
    {
        LabHero hero = _session.Setup.Hero;
        LabRank? on = hero.Skills.ElementAtOrDefault(_key);
        LabChoice[] all = [new("", "Nothing"), .. guide.Skills.Where(s => s.Unlock <= hero.Level && (s.Id == on?.Name || hero.Skills.All(h => h.Name != s.Id)))
            .Select(s => new LabChoice(s.Id, s.Name))];
        Skill.Show(all, all.FirstOrDefault(s => s.Id == (on?.Name ?? "")));
        Rank.Show(on?.Rank ?? 1, 1, guide.MostRank);
        HasSkill = on is not null;
        // Its text can have places for numbers only the game fills in.
        string text = guide.Skills.FirstOrDefault(s => s.Id == on?.Name)?.Text ?? "";
        About = text.Contains('{') ? "" : text;
    }

    private void Put(string? skill, int? rank) => _ = _session.ChangeHeroAsync(hero =>
    {
        List<LabRank> keys = [.. hero.Skills];
        LabRank? on = keys.ElementAtOrDefault(_key);
        if (skill == "" && on is not null)
            keys.RemoveAt(_key);
        else if (on is not null)
            keys[_key] = new(skill ?? on.Name, rank ?? on.Rank);
        else if (skill is { Length: > 0 })
            keys.Add(new(skill, rank ?? 1));
        return hero with { Skills = keys };
    });
}

public sealed partial class LabSkillsViewModel(LabSession session) : ObservableObject
{
    public ObservableCollection<LabSkillViewModel> Keys { get; } = [];

    [ObservableProperty]
    public partial string Left { get; private set; } = "";

    public void Show()
    {
        if (session.Build?.Guide is not { } guide)
            return;
        Keys.Fit(guide.SkillKeys, i => new LabSkillViewModel(session, i));
        foreach (LabSkillViewModel key in Keys)
            key.Show(guide);
        if (session.Answer.Error.Length == 0)
            Left = session.Answer.SkillPoints == 1 ? "1 point left" : $"{session.Answer.SkillPoints} points left";
    }
}

/// <summary>A number of the game to try out.</summary>
public sealed partial class LabRuleViewModel : ObservableObject
{
    private readonly LabWord _rule;

    public LabRuleViewModel(LabSession session, LabWord rule)
    {
        _rule = rule;
        Value = new(0, value => _ = session.ChangeAsync(s =>
        {
            Dictionary<string, int> rules = new(s.Rules) { [rule.Word] = (int)value };
            if ((int)value == rule.Usual)
                rules.Remove(rule.Word);
            return s with { Rules = rules };
        }));
    }

    public string Word => _rule.Word;

    public string Name => _rule.Name;

    public string About => _rule.About;

    public string Usual => $"game: {_rule.Usual}";

    public LabNumberField Value { get; }

    [ObservableProperty]
    public partial bool IsChanged { get; private set; }

    public void Show(LabSetup setup)
    {
        Value.Show(setup.Rules.GetValueOrDefault(_rule.Word, _rule.Usual), _rule.Least, _rule.Most);
        IsChanged = setup.Rules.ContainsKey(_rule.Word);
    }
}

public sealed partial class LabRulesViewModel(LabSession session) : ObservableObject
{
    private LabGuide? _shown;

    public ObservableCollection<LabRuleViewModel> Rules { get; } = [];

    [RelayCommand]
    private void ResetRules() => _ = session.ChangeAsync(s => s with { Rules = new Dictionary<string, int>() });

    public void Show()
    {
        if (session.Build?.Guide is not { } guide)
            return;
        if (_shown != guide)
        {
            _shown = guide;
            Rules.Clear();
            foreach (LabWord rule in guide.Rules)
                Rules.Add(new LabRuleViewModel(session, rule));
        }
        foreach (LabRuleViewModel rule in Rules)
            rule.Show(session.Setup);
    }
}
