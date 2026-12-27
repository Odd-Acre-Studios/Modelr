using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Modelr.Modules.Playtest;

/// <summary>How a batch of runs went, as a page to read and as data for another program.</summary>
internal sealed record Report(Batch Batch, IReadOnlyList<RunOutcome> Runs, bool Repeatable, TimeSpan Took)
{
    private const int ErrorsShown = 20;

    private const string Style = """
        body { font: 15px/1.5 system-ui, sans-serif; background: #14161c; color: #e6e8ee; max-width: 1000px; margin: 2em auto; padding: 0 1em }
        h1 { font-size: 1.6em; margin-bottom: 0 } h2 { font-size: 1.15em; margin-top: 2em } p { color: #aab0bf }
        table { border-collapse: collapse; width: 100% } td, th { padding: .35em .8em; border-bottom: 1px solid #2a2e39; text-align: right }
        td:first-child, th:first-child { text-align: left } th { color: #aab0bf; font-weight: 600 }
        pre { background: #1c1f28; padding: .8em; white-space: pre-wrap; overflow-wrap: anywhere } .bad { color: #ff8f8f }
        .wide { overflow-x: auto }
        """;

    /// <summary>What the runs kept, for a game that keeps files.</summary>
    public KeptSummary Kept { get; init; } = KeptSummary.Nothing;

    /// <summary>The game's numbers in the order it gave them, with each run's value.</summary>
    private IReadOnlyList<(string Name, double[] Values)> Numbers =>
        [.. Runs.SelectMany(r => r.Result?.Numbers ?? []).GroupBy(n => n.Name).Select(g => (g.Key, g.Select(n => n.Value).Order().ToArray()))];

    public JsonObject Data()
    {
        JsonObject data = JsonSerializer.SerializeToNode(Played(), Contract.Json)!.AsObject();
        if (Kept.Any)
            data["keptFiles"] = JsonSerializer.SerializeToNode(Kept, Contract.Json);
        return data;
    }

    private object Played() => new
    {
        Contract = Contract.Version,
        Game = Batch.Build.Name,
        Batch.Build.Version,
        Batch.Scenario,
        Batch.Minutes,
        Repeatable,
        Seconds = Math.Round(Took.TotalSeconds, 1),
        Runs = Runs.Select(r => new { r.Seed, r.Problem, r.Result?.Outcome, r.Result?.Fingerprint, r.Result?.Errors, r.Result?.Numbers }),
    };

    public string Html()
    {
        var page = new StringBuilder("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">")
            .Append($"<title>{Safe(Batch.Build.Name)} playtest</title><style>{Style}</style></head><body>")
            .Append($"<h1>{Safe(Batch.Build.Name)} {Safe(Batch.Build.Version)}</h1>")
            .Append($"<p>{Safe(Batch.Scenario.Length > 0 ? Batch.Scenario : "The game's own default")}. {Runs.Count} of {Batch.Runs} runs, ")
            .Append($"up to {Text(Batch.Minutes)} minutes each, played in {Time(Took)}. ")
            .Append(Repeatable ? "The same seed plays the same way.</p>" : "<span class=\"bad\">The same seed doesn't play the same way.</span></p>");
        AddOutcomes(page);
        AddNumbers(page);
        AddProblems(page);
        AddKept(page);
        AddRuns(page);
        return page.Append("</body></html>\n").ToString();
    }

    public static string Time(TimeSpan time) => time.TotalMinutes < 1 ? $"{time.Seconds} seconds"
        : time.TotalHours < 1 ? $"{time.Minutes} min {time.Seconds} s" : $"{(int)time.TotalHours} h {time.Minutes} min";

    public static string Size(long bytes) => bytes >= 1_000_000_000 ? FormattableString.Invariant($"{bytes / 1e9:0.#} GB")
        : bytes >= 1_000_000 ? FormattableString.Invariant($"{bytes / 1e6:0.#} MB") : FormattableString.Invariant($"{Math.Ceiling(bytes / 1e3)} KB");

    /// <summary>What became of the kept files, a line for each thing to know. None for a game that keeps no files.</summary>
    public IEnumerable<string> AboutKept()
    {
        if (!Kept.Any)
            yield break;
        yield return Kept.Files == 0 ? "None of the files the runs kept are in the zip."
            : $"The zip has {Kept.Files} files that {Kept.Runs} runs kept ({Size(Kept.Bytes)}), in a folder for each seed.";
        if (Kept.CutOff.Count > 0)
            yield return $"{Seeds(Kept.CutOff)} didn't finish: the files are as they were when the job was stopped.";
        IGrouping<string, int>[] reasons = [.. Kept.LeftOut.GroupBy(l => l.Why, l => l.Seed).OrderByDescending(g => g.Count())];
        foreach (IGrouping<string, int> reason in reasons.Take(ErrorsShown))
            yield return $"Files left out, {Seeds(reason).ToLowerInvariant()}: {reason.Key}";
        if (reasons.Length > ErrorsShown)
            yield return $"And {reasons.Length - ErrorsShown} more reasons, in results.json.";
    }

    private static string Seeds(IEnumerable<int> seeds)
    {
        int[] each = [.. seeds.Distinct()];
        return $"Seeds {string.Join(", ", each.Take(10))}{(each.Length > 10 ? " and more" : "")}";
    }

    private void AddKept(StringBuilder page)
    {
        if (!Kept.Any)
            return;
        page.Append("<h2>Kept files</h2>");
        foreach (string line in AboutKept())
            page.Append($"<p>{Safe(line)}</p>");
    }

    private void AddOutcomes(StringBuilder page)
    {
        page.Append("<h2>How they ended</h2><table><tr><th>Ending</th><th>Runs</th><th>Share</th></tr>");
        foreach (IGrouping<string, RunOutcome> same in Runs.GroupBy(r => r.Result is null ? "failed" : r.Result.Outcome ?? "unknown")
            .OrderByDescending(g => g.Count()))
            page.Append($"<tr><td>{Safe(same.Key)}</td><td>{same.Count()}</td><td>{Text(100.0 * same.Count() / Runs.Count)}%</td></tr>");
        page.Append("</table>");
    }

    private void AddNumbers(StringBuilder page)
    {
        if (Numbers.Count == 0)
            return;
        page.Append("<h2>Numbers</h2><table><tr><th></th><th>Lowest</th><th>Middle</th><th>Average</th><th>Highest</th></tr>");
        foreach ((string name, double[] values) in Numbers)
            page.Append($"<tr><td>{Safe(name)}</td><td>{Text(values[0])}</td><td>{Text(Middle(values))}</td>")
                .Append($"<td>{Text(values.Average())}</td><td>{Text(values[^1])}</td></tr>");
        page.Append("</table>");
    }

    private void AddProblems(StringBuilder page)
    {
        List<IGrouping<string, int>> problems =
        [
            .. Runs.SelectMany(r => r.Problem is { } problem ? [(Said: problem, r.Seed)] : (r.Result?.Errors ?? []).Select(e => (Said: e, r.Seed)))
                .GroupBy(p => p.Said, p => p.Seed).OrderByDescending(g => g.Count()),
        ];
        page.Append("<h2>Problems</h2>");
        if (problems.Count == 0)
            page.Append("<p>None: no run failed, and the game had no errors.</p>");
        foreach (IGrouping<string, int> problem in problems.Take(ErrorsShown))
            page.Append($"<p>{Seeds(problem)}:</p>")
                .Append($"<pre class=\"bad\">{Safe(problem.Key.Trim())}</pre>");
        if (problems.Count > ErrorsShown)
            page.Append($"<p>And {problems.Count - ErrorsShown} more kinds, in the zip.</p>");
    }

    private void AddRuns(StringBuilder page)
    {
        string[] names = [.. Numbers.Select(n => n.Name)];
        page.Append("<h2>Every run</h2><div class=\"wide\"><table><tr><th>Seed</th><th>Ending</th>");
        foreach (string name in names)
            page.Append($"<th>{Safe(name)}</th>");
        page.Append("</tr>");
        foreach (RunOutcome run in Runs)
        {
            page.Append($"<tr><td>{run.Seed}</td><td>{Safe(run.Result is null ? "failed" : run.Result.Outcome ?? "unknown")}</td>");
            foreach (string name in names)
                page.Append($"<td>{(run.Result?.Numbers?.FirstOrDefault(n => n.Name == name) is { } number ? Text(number.Value) : "")}</td>");
            page.Append("</tr>");
        }
        page.Append("</table></div>");
    }

    internal static double Middle(double[] sorted) => sorted.Length % 2 == 1 ? sorted[sorted.Length / 2]
        : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;

    private static string Text(double value) =>
        value.ToString(Math.Abs(value) >= 1000 ? "#,0" : "0.##", CultureInfo.InvariantCulture);

    private static string Safe(string text) => WebUtility.HtmlEncode(text);
}
