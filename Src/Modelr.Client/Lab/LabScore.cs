using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace Modelr.Client.Lab;

/// <summary>How a setup against another came out.</summary>
public enum LabVerdict
{
    TooClose,
    Better,
    Worse,
}

/// <summary>What the fights of one setup at one level came to.</summary>
public sealed record LabScore
{
    /// <summary>How sure a difference has to be before it is called one: right 95 times in 100.</summary>
    private const double Doubt = 0.05;

    public int Fights { get; init; }

    public int Won { get; init; }

    public int Died { get; init; }

    /// <summary>Not won when its time was up, or won too late.</summary>
    public int Slow { get; init; }

    /// <summary>Runs that crashed or never answered. They count for nothing.</summary>
    public int Broken { get; init; }

    /// <summary>Of all its fights together.</summary>
    public double Minutes { get; init; }

    /// <summary>How long the Mac took for them.</summary>
    public double Seconds { get; init; }

    public double Rate => Fights == 0 ? 0 : (double)Won / Fights;

    public double Average => Fights == 0 ? 0 : Minutes / Fights;

    public static LabScore operator +(LabScore one, LabScore other) => new()
    {
        Fights = one.Fights + other.Fights, Won = one.Won + other.Won, Died = one.Died + other.Died, Slow = one.Slow + other.Slow,
        Broken = one.Broken + other.Broken, Minutes = one.Minutes + other.Minutes, Seconds = one.Seconds + other.Seconds,
    };

    /// <summary>From how many to how many out of all it could really be, given how few fights there were (Wilson, 95%).</summary>
    public (double Low, double High) Range()
    {
        if (Fights == 0)
            return (0, 1);
        const double z = 1.96;
        double n = Fights, p = Rate, d = 1 + z * z / n;
        double center = (p + z * z / (2 * n)) / d, half = z * Math.Sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / d;
        return (Math.Max(0, center - half), Math.Min(1, center + half));
    }

    /// <summary>
    /// Whether this one is better, worse, or can't be told apart. With many setups one of them is always lucky, so the more that
    /// are looked at, the clearer a difference has to be.
    /// </summary>
    public LabVerdict Against(LabScore other, int compared = 1)
    {
        if (Fights == 0 || other.Fights == 0)
            return LabVerdict.TooClose;
        double both = (double)(Won + other.Won) / (Fights + other.Fights);
        double error = Math.Sqrt(both * (1 - both) * (1.0 / Fights + 1.0 / other.Fights));
        if (error == 0)
            return LabVerdict.TooClose;
        double apart = (Rate - other.Rate) / error, needed = Needed(Math.Max(1, compared));
        return apart > needed ? LabVerdict.Better : apart < -needed ? LabVerdict.Worse : LabVerdict.TooClose;
    }

    /// <summary>About how many points out of 100 a number can be off with this many fights.</summary>
    public static int OffBy(int fights) => (int)Math.Round(196 * Math.Sqrt(0.25 / Math.Max(1, fights)));

    /// <summary>Reads what the playtest module made: results.json in its zip.</summary>
    /// <param name="longest">A win after this many minutes is too slow. 0 for no limit.</param>
    public static LabScore Read(string zipPath, LabGuide guide, double longest)
    {
        using ZipArchive zip = ZipFile.OpenRead(zipPath);
        ZipArchiveEntry entry = zip.GetEntry("results.json") ?? throw new InvalidDataException("There is no results.json in it.");
        using Stream stream = entry.Open();
        Batch batch = JsonSerializer.Deserialize<Batch>(stream, LabJson.Options) ?? throw new InvalidDataException("Its results.json is empty.");
        var score = new LabScore { Seconds = batch.Seconds };
        foreach (Run run in batch.Runs)
        {
            if (run.Problem is not null || run.Outcome is null)
            {
                score = score with { Broken = score.Broken + 1 };
                continue;
            }
            double minutes = run.Numbers?.FirstOrDefault(n => n.Name == guide.Minutes)?.Value ?? 0;
            bool won = run.Outcome == guide.Won, late = run.Outcome == guide.Late || (won && longest > 0 && minutes > longest);
            score = score with
            {
                Fights = score.Fights + 1,
                Won = score.Won + (won && !late ? 1 : 0),
                Slow = score.Slow + (late ? 1 : 0),
                Died = score.Died + (won || late ? 0 : 1),
                Minutes = score.Minutes + minutes,
            };
        }
        return score;
    }

    /// <summary>How many standard errors apart, when each of several gets its share of the doubt.</summary>
    private static double Needed(int compared)
    {
        // Two sides. Halving the interval is plenty exact, and needs no table.
        double tail = Doubt / compared / 2, low = 0, high = 10;
        for (int i = 0; i < 60; i++)
        {
            double middle = (low + high) / 2;
            (low, high) = Tail(middle) > tail ? (middle, high) : (low, middle);
        }
        return low;
    }

    /// <summary>How much of a normal distribution lies beyond z (Abramowitz and Stegun, 7.1.26).</summary>
    private static double Tail(double z)
    {
        double x = z / Math.Sqrt(2), t = 1 / (1 + 0.3275911 * x);
        double sum = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 + t * (-1.453152027 + t * 1.061405429))));
        return sum * Math.Exp(-x * x) / 2;
    }

    private sealed record Batch
    {
        public double Seconds { get; init; }

        public IReadOnlyList<Run> Runs { get; init; } = [];
    }

    private sealed record Run
    {
        public string? Problem { get; init; }

        public string? Outcome { get; init; }

        public IReadOnlyList<RunNumber>? Numbers { get; init; }
    }

    private sealed record RunNumber(string Name, double Value);

    /// <summary>As people read it: 41%.</summary>
    public static string Percent(double part) => (part * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
}
