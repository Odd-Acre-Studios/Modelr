using System.Text.Json;

namespace Modelr.Client.Lab;

/// <summary>What a person wants to know. Each makes other setups out of the same hero.</summary>
public enum LabAsk
{
    /// <summary>One hero, as it is.</summary>
    Quick,

    /// <summary>Every mix of the pieces chosen.</summary>
    Best,

    /// <summary>One good roll more of each bonus chosen.</summary>
    Worth,

    /// <summary>A bonus or a rule, from low to high.</summary>
    Step,

    /// <summary>Some heroes side by side.</summary>
    Compare,
}

/// <summary>A piece to try, and what to call it.</summary>
public sealed record LabTry(string Name, LabPiece Piece);

/// <summary>What to step through: a rule of the game by its word, or one of the hero's numbers by its id.</summary>
public sealed record LabStep(bool IsRule, string Id, double From, double To, int Steps);

/// <summary>Everything filled in on the Fight lab's page. Always whole, and changed by making another, so any of them can be kept or pasted.</summary>
public sealed record LabSetup
{
    /// <summary>More setups than this at once would take days.</summary>
    public const int MostSetups = 100;

    public const int MostSteps = 12;

    public const int MostLevels = 12;

    /// <summary>How many fights each setup gets, and what that is good for.</summary>
    public static readonly IReadOnlyList<(int Fights, string For)> Amounts = [(100, "a rough idea"), (400, "good"), (1000, "sure")];

    public LabAsk Ask { get; init; }

    public LabHero Hero { get; init; } = new();

    /// <summary>The hero it started from, to say what has changed.</summary>
    public LabHero Start { get; init; } = new();

    public IReadOnlyList<LabGoal> Goals { get; init; } = [];

    public IReadOnlyList<LabTry> Tries { get; init; } = [];

    /// <summary>The bonuses to try one more of, by id.</summary>
    public IReadOnlyList<string> Bonuses { get; init; } = [];

    public LabStep? Step { get; init; }

    /// <summary>Those beside the hero itself.</summary>
    public IReadOnlyList<LabHero> Others { get; init; } = [];

    public IReadOnlyList<int> Levels { get; init; } = [];

    public int Fights { get; init; } = 100;

    /// <summary>The other words of the fight that were chosen. One left out is as the build says.</summary>
    public IReadOnlyDictionary<string, int> Fight { get; init; } = new Dictionary<string, int>();

    /// <summary>Only the rules that aren't the game's own.</summary>
    public IReadOnlyDictionary<string, int> Rules { get; init; } = new Dictionary<string, int>();

    /// <summary>Whether a win has to be within the game's own time.</summary>
    public bool OnTime { get; init; } = true;

    /// <summary>Where a build starts.</summary>
    public static LabSetup For(LabGuide guide) => new()
    {
        Hero = guide.Heroes[0],
        Start = guide.Heroes[0],
        Levels = [guide.Level.Usual],
        Bonuses = [.. guide.Bonuses.Take(4).Select(b => b.Id)],
        Step = guide.Rules.Count > 0 ? StepOf(guide.Rules[0]) : null,
    };

    /// <summary>Through all of a rule, unless something else is typed.</summary>
    public static LabStep StepOf(LabWord rule) => new(true, rule.Word, rule.Least, rule.Most, 4);

    /// <summary>The same setup for another build: what that one doesn't have is left out. Its rules program checks the hero.</summary>
    public LabSetup FittedTo(LabGuide guide)
    {
        if (Hero.Gear.Count == 0 || Start.Gear.Count == 0)
            return For(guide);
        bool Knows(IEnumerable<LabWord> words, string word, int value) => words.Any(w => w.Word == word && Takes(w, value));
        int[] levels = [.. Levels.Where(l => Takes(guide.Level, l)).Distinct().Order().Take(MostLevels)];
        return this with
        {
            Levels = levels.Length > 0 ? levels : [guide.Level.Usual],
            Fights = Amounts.Any(a => a.Fights == Fights) ? Fights : Amounts[0].Fights,
            Bonuses = [.. Bonuses.Where(b => guide.Bonus(b) is not null)],
            Tries = [.. Tries.Where(t => guide.Slots.Contains(t.Piece.Slot))],
            Step = Step is null || (Step.IsRule ? guide.Rules.Any(r => r.Word == Step.Id) : guide.Bonus(Step.Id) is not null) ? Step : For(guide).Step,
            Fight = Fight.Where(f => Knows(guide.Fight.Skip(1), f.Key, f.Value)).ToDictionary(),
            Rules = Rules.Where(r => Knows(guide.Rules, r.Key, r.Value)).ToDictionary(),
        };
    }

    public static bool Takes(LabWord word, int value) =>
        word.Options.Count > 0 ? word.Options.Any(o => o.Value == value) : value >= word.Least && value <= word.Most;

    public string Write() => JsonSerializer.Serialize(this, LabJson.Options);

    /// <summary>A setup someone copied, or why it isn't one.</summary>
    public static (LabSetup? Setup, string? Problem) Read(string? text, LabGuide guide)
    {
        const string No = "That isn't a setup of the Fight lab. Use Copy setup to get one.";
        try
        {
            LabSetup? setup = JsonSerializer.Deserialize<LabSetup>(text ?? "", LabJson.Options);
            return setup is { Hero.Gear.Count: > 0 } ? (setup.FittedTo(guide), null) : (null, No);
        }
        catch (JsonException)
        {
            return (null, No);
        }
    }
}
