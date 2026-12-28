using System.Globalization;
using System.Text.Json;
using Modelr.Core.Modules;

namespace Modelr.Client.Lab;

/// <summary>One thing to fight with: a hero, and the rules that differ from the game's own.</summary>
public sealed record LabPlan(string Name, LabHero Hero, IReadOnlyDictionary<string, int> Rules)
{
    /// <summary>Where it is on the line, when stepping through a number.</summary>
    public double? X { get; init; }
}

/// <summary>Turns a question into what has to be fought. The first plan is what the others are measured against.</summary>
public static class LabPlans
{
    /// <summary>A good roll is this far from the worst one to the best one.</summary>
    private const float Good = 0.9f;

    /// <summary>What a bonus rolls on the best gear this hero has: for each, the kind of item where it can be biggest.</summary>
    public static async Task<IReadOnlyDictionary<string, LabRoll>> RollsAsync(
        ILabProgram program, LabGuide guide, LabHero hero, CancellationToken cancellationToken)
    {
        int level = hero.Gear.Select(g => g.Level).DefaultIfEmpty(1).Max();
        List<LabRoll> all = [];
        foreach (LabItemKind item in guide.Items)
            all.AddRange((await program.AskAsync(new LabQuestion("rolls") { Type = item.Id, Level = level }, cancellationToken)).Rolls);
        return all.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.MaxBy(r => r.Best)!);
    }

    /// <param name="rolls">From <see cref="RollsAsync"/>.</param>
    /// <param name="numbers">What the hero has now, by id.</param>
    public static (IReadOnlyList<LabPlan> Plans, string? Problem) Make(
        LabGuide guide, LabSetup setup, IReadOnlyDictionary<string, LabRoll> rolls, IReadOnlyList<LabNumber> numbers) => setup.Ask switch
    {
        LabAsk.Best => Best(setup),
        LabAsk.Worth => Worth(guide, setup, rolls),
        LabAsk.Step => Step(guide, setup, numbers),
        LabAsk.Compare => Compare(setup),
        _ => ([AsItIs(setup, setup.Hero.Name)], null),
    };

    /// <summary>The scenario for one level: one line, as Modelr makes a job of every line.</summary>
    public static string Scenario(LabGuide guide, LabSetup setup, LabPlan plan, int level) =>
        JsonSerializer.Serialize(new { play = Words(guide, setup, plan, level), hero = plan.Hero }, LabJson.Options);

    /// <summary>The words of a scenario, such as "rush=67 bot=2".</summary>
    public static string Words(LabGuide guide, LabSetup setup, LabPlan plan, int level)
    {
        List<string> words = [guide.Level.Word + "=" + Number(level)];
        foreach (LabWord word in guide.Fight.Skip(1))
        {
            if (setup.Fight.TryGetValue(word.Word, out int chosen))
                words.Add(word.Word + "=" + Number(chosen));
            else if (word.Without.Length == 0)
                words.Add(word.Word + "=" + Number(word.Usual));
        }
        words.AddRange(plan.Rules.Where(r => guide.Rules.Any(w => w.Word == r.Key && w.Usual != r.Value)).Select(r => r.Key + "=" + Number(r.Value)));
        return string.Join(' ', words);
    }

    /// <summary>What keeps a plan from being sent, or null.</summary>
    public static string? TooLong(string scenario) => scenario.Length <= ValueRules.LongestText ? null
        : $"This hero is too big to send: {scenario.Length:N0} characters, and {ValueRules.LongestText:N0} fit.";

    /// <summary>A value of a bonus as people write it.</summary>
    public static string Show(double value, bool flat) => flat ? Short(value) : value.ToString("0.#", CultureInfo.InvariantCulture) + "%";

    /// <summary>A big number in a few characters: 19.4M.</summary>
    public static string Short(double value) => Math.Abs(value) switch
    {
        >= 1e9 => (value / 1e9).ToString("0.##", CultureInfo.InvariantCulture) + "B",
        >= 1e6 => (value / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + "M",
        >= 1e4 => (value / 1e3).ToString("0", CultureInfo.InvariantCulture) + "K",
        _ => value.ToString("N0", CultureInfo.InvariantCulture),
    };

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static LabPlan AsItIs(LabSetup setup, string name = "As it is") => new(name.Length > 0 ? name : "As it is", setup.Hero, setup.Rules);

    private static (IReadOnlyList<LabPlan>, string?) Best(LabSetup setup)
    {
        // A piece the hero already wears would only be fought twice.
        IGrouping<string, LabTry>[] slots = [.. setup.Tries.Where(t => setup.Hero.Wears(t.Piece.Slot)?.IsSame(t.Piece) != true).GroupBy(t => t.Piece.Slot)];
        if (slots.Length == 0)
            return ([AsItIs(setup)], "Tick some pieces to try.");
        long count = slots.Aggregate(1L, (all, slot) => Math.Min(all * (slot.Count() + 1), 1_000_000_000));
        if (count > LabSetup.MostSetups)
            return ([], $"That makes {(count >= 1_000_000_000 ? "over a billion" : count.ToString("N0", CultureInfo.InvariantCulture))} mixes, and {LabSetup.MostSetups} is the most at once. Tick fewer pieces.");
        IEnumerable<(LabHero Hero, IReadOnlyList<string> Names)> mixes = [(setup.Hero, [])];
        foreach (IGrouping<string, LabTry> slot in slots)
            mixes = [.. mixes.SelectMany(mix => slot.Select(t => (mix.Hero.Wearing(t.Piece), (IReadOnlyList<string>)[.. mix.Names, t.Name])).Prepend(mix))];
        return ([.. mixes.Select(m => new LabPlan(m.Names.Count == 0 ? "As it is" : string.Join(", ", m.Names), m.Hero, setup.Rules))], null);
    }

    private static (IReadOnlyList<LabPlan>, string?) Worth(LabGuide guide, LabSetup setup, IReadOnlyDictionary<string, LabRoll> rolls)
    {
        List<LabPlan> plans = [AsItIs(setup)];
        foreach (string id in setup.Bonuses)
        {
            if (guide.Bonus(id) is not { } bonus || !rolls.TryGetValue(id, out LabRoll? roll))
                continue;
            float value = roll.Worst + (roll.Best - roll.Worst) * Good;
            value = bonus.Flat ? MathF.Round(value) : MathF.Round(value, 1);
            plans.Add(new LabPlan($"+ {Show(value, bonus.Flat)} {bonus.Name}", With(setup.Hero, id, value), setup.Rules));
        }
        return (plans, plans.Count == 1 ? "Choose at least one bonus to try." : null);
    }

    private static (IReadOnlyList<LabPlan>, string?) Step(LabGuide guide, LabSetup setup, IReadOnlyList<LabNumber> numbers)
    {
        if (setup.Step is not { } step)
            return ([], "Choose a number to step through.");
        if (!(step.From < step.To))
            return ([], "It has to go from a lower number to a higher one.");
        int count = Math.Clamp(step.Steps, 1, LabSetup.MostSteps);
        IEnumerable<double> values = Enumerable.Range(0, count + 1).Select(i => step.From + (step.To - step.From) * i / count);
        return step.IsRule ? StepRule(guide, setup, step.Id, values) : StepBonus(guide, setup, step.Id, values, numbers);
    }

    private static (IReadOnlyList<LabPlan>, string?) StepRule(LabGuide guide, LabSetup setup, string id, IEnumerable<double> values)
    {
        if (guide.Rules.FirstOrDefault(r => r.Word == id) is not { } rule)
            return ([], "This build doesn't have that rule.");
        int[] whole = [.. values.Select(v => (int)Math.Round(v)).Distinct()];
        if (whole[0] < rule.Least || whole[^1] > rule.Most)
            return ([], $"{rule.Name} goes from {rule.Least} to {rule.Most}.");
        return ([.. whole.Select(v => new LabPlan(Number(v), setup.Hero, new Dictionary<string, int>(setup.Rules) { [id] = v }) { X = v })], null);
    }

    private static (IReadOnlyList<LabPlan>, string?) StepBonus(
        LabGuide guide, LabSetup setup, string id, IEnumerable<double> values, IReadOnlyList<LabNumber> numbers)
    {
        if (guide.Bonus(id) is not { } bonus || numbers.FirstOrDefault(n => n.Id == id) is not { } has)
            return ([], "This hero's numbers don't have that one.");
        double[] all = [.. values.Select(v => Math.Round(v, 1))];
        // Bonuses can only be added. What it wears would have to go to get below what it has.
        if (all[0] < has.Value - 0.05)
            return ([], $"This hero already has {Show(has.Value, bonus.Flat)} {bonus.Name}. Start there or higher, or take some off first.");
        if (bonus.Most > 0 && all[^1] > bonus.Most)
            return ([], $"More than {Show(bonus.Most, bonus.Flat)} {bonus.Name} does nothing.");
        return ([.. all.Select(v => new LabPlan(Show(v, bonus.Flat), With(setup.Hero, id, (float)Math.Round(v - has.Value, 1)), setup.Rules) { X = v })], null);
    }

    private static (IReadOnlyList<LabPlan>, string?) Compare(LabSetup setup) =>
        ([AsItIs(setup, setup.Hero.Name), .. setup.Others.Select(h => new LabPlan(h.Name, h, setup.Rules))],
            setup.Others.Count == 0 ? "Choose at least one hero to compare it with." : null);

    private static LabHero With(LabHero hero, string id, float value) =>
        value <= 0 ? hero : hero with { Extra = [.. hero.Extra, new LabBonus(id, value)] };
}
