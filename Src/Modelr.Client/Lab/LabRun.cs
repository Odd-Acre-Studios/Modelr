using System.Globalization;
using System.Text;

namespace Modelr.Client.Lab;

/// <summary>One job on the Mac for one setup at one level.</summary>
public sealed record LabJob(string Id)
{
    /// <summary>What it came to, once it is done and here.</summary>
    public LabScore? Score { get; init; }

    /// <summary>Why it will never have a score.</summary>
    public string? Problem { get; init; }

    public bool IsOpen => Score is null && Problem is null;
}

/// <summary>One line of the results: a setup at one level.</summary>
public sealed record LabEntry(int Plan, string Name, int Level)
{
    public double? X { get; init; }

    public string Scenario { get; init; } = "";

    /// <summary>More than one once more fights were asked for.</summary>
    public IReadOnlyList<LabJob> Jobs { get; init; } = [];

    public LabScore Score => Jobs.Select(j => j.Score).OfType<LabScore>().Aggregate(new LabScore(), (all, one) => all + one);

    public string? Problem => Jobs.Select(j => j.Problem).FirstOrDefault(p => p is not null);

    /// <summary>What the others are measured against.</summary>
    public bool IsFirst => Plan == 0;
}

/// <summary>What was sent to the Mac together, and what has come back. Kept on this PC, so it goes on after the app was closed.</summary>
public sealed record LabRun
{
    /// <summary>The fights take turns with the seeds, and a build's choices that go in turn start with the first of four.</summary>
    public const int FirstSeed = 4;

    public string Build { get; init; } = "";

    public LabAsk Ask { get; init; }

    /// <summary>What was stepped through, if anything.</summary>
    public string Stepped { get; init; } = "";

    public DateTimeOffset StartedUtc { get; init; }

    /// <summary>How many fights each setup has been given in all.</summary>
    public int Fights { get; init; }

    /// <summary>How long a fight can last, in minutes of the game.</summary>
    public double Longest { get; init; }

    /// <summary>A win after this many minutes is too slow. 0 for no limit.</summary>
    public double Clock { get; init; }

    /// <summary>What a level is called here.</summary>
    public string LevelName { get; init; } = "";

    public IReadOnlyList<LabEntry> Entries { get; init; } = [];

    public IEnumerable<LabJob> Jobs => Entries.SelectMany(e => e.Jobs);

    public bool IsDone => Jobs.All(j => !j.IsOpen);

    public IEnumerable<IGrouping<int, LabEntry>> Levels => Entries.GroupBy(e => e.Level);

    /// <summary>How long the Mac takes for one fight, from what is back, or null.</summary>
    public double? SecondsAFight
    {
        get
        {
            LabScore[] all = [.. Jobs.Select(j => j.Score).OfType<LabScore>().Where(s => s.Seconds > 0)];
            int fights = all.Sum(s => s.Fights + s.Broken);
            return fights == 0 ? null : all.Sum(s => s.Seconds) / fights;
        }
    }

    public LabRun With(string job, Func<LabJob, LabJob> change) => this with
    {
        Entries = [.. Entries.Select(e => e.Jobs.Any(j => j.Id == job) ? e with { Jobs = [.. e.Jobs.Select(j => j.Id == job ? change(j) : j)] } : e)],
    };

    /// <summary>Against the first at its level, given how many others there are.</summary>
    public LabVerdict Against(LabEntry entry)
    {
        LabEntry[] beside = [.. Entries.Where(e => e.Level == entry.Level)];
        return beside.FirstOrDefault(e => e.IsFirst) is { } first && first != entry ? entry.Score.Against(first.Score, beside.Length - 1) : LabVerdict.TooClose;
    }

    /// <summary>The answer in a sentence, for the middle level.</summary>
    public string InShort()
    {
        LabEntry[][] levels = [.. Levels.Select(l => l.Where(e => e.Score.Fights > 0).ToArray()).Where(l => l.Length > 0)];
        if (levels.Length == 0)
            return IsDone ? "None of the fights came back." : "The first results are on their way.";
        LabEntry[] here = levels[(levels.Length - 1) / 2];
        string at = $"at {LevelName} {here[0].Level}";
        LabEntry best = here.MaxBy(e => e.Score.Rate)!;
        if (here.Length == 1)
            return $"{best.Name} wins {LabScore.Percent(best.Score.Rate)} of the fights{(Clock > 0 ? " in time" : "")} {at}.";
        if (here.FirstOrDefault(e => e.IsFirst) is not { } first)
            return $"\"{best.Name}\" wins most {at}: {LabScore.Percent(best.Score.Rate)}.";
        string from = $"{LabScore.Percent(best.Score.Rate)} instead of {LabScore.Percent(first.Score.Rate)}";
        if (Against(best) == LabVerdict.Better)
            return Ask == LabAsk.Step ? $"{Stepped} at {best.Name} is best {at}: {from}." : $"\"{best.Name}\" is best {at}: {from}.";
        if (Ask == LabAsk.Step)
        {
            LabEntry worst = here.MinBy(e => e.Score.Rate)!;
            return Against(worst) == LabVerdict.Worse
                ? $"{Stepped} is best left at {first.Name} {at}. At {worst.Name} it is {LabScore.Percent(worst.Score.Rate)} instead of {LabScore.Percent(first.Score.Rate)}."
                : $"Changing {Stepped} makes no clear difference {at}.";
        }
        return $"Nothing clearly beats \"{first.Name}\" {at}.";
    }

    /// <summary>Everything as text, to paste somewhere.</summary>
    public string Text()
    {
        var text = new StringBuilder();
        text.AppendLine($"{Build}, {Fights} fights for each setup" + (Clock > 0 ? string.Create(CultureInfo.InvariantCulture, $", won within {Clock:0.#} minutes") : ""));
        text.AppendLine(InShort());
        foreach (IGrouping<int, LabEntry> level in Levels)
        {
            text.AppendLine().AppendLine($"{LevelName} {level.Key}");
            text.AppendLine("Setup | Won | Could be | Died | Too slow | Minutes | Against the first");
            foreach (LabEntry entry in Ordered(level))
                text.AppendLine(string.Join(" | ", Cells(entry)));
        }
        return text.ToString();
    }

    /// <summary>Best first, unless they are steps.</summary>
    public IReadOnlyList<LabEntry> Ordered(IEnumerable<LabEntry> level) =>
        Ask == LabAsk.Step ? [.. level] : [.. level.OrderByDescending(e => e.Score.Rate).ThenBy(e => e.Plan)];

    /// <summary>Against the first, in words.</summary>
    public string Verdict(LabEntry entry) => entry.IsFirst ? "measured against" : entry.Score.Fights == 0 ? "" : Against(entry) switch
    {
        LabVerdict.Better => "better",
        LabVerdict.Worse => "worse",
        _ => "too close to tell",
    };

    private IEnumerable<string> Cells(LabEntry entry)
    {
        LabScore score = entry.Score;
        if (score.Fights == 0)
            return [entry.Name, entry.Problem ?? "not back yet"];
        (double low, double high) = score.Range();
        return
        [
            entry.Name, LabScore.Percent(score.Rate), $"{LabScore.Percent(low)} to {LabScore.Percent(high)}", LabScore.Percent((double)score.Died / score.Fights),
            LabScore.Percent((double)score.Slow / score.Fights), score.Average.ToString("0.0", CultureInfo.InvariantCulture), Verdict(entry),
        ];
    }
}
