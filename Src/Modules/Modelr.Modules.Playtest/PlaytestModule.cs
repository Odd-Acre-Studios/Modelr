using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Modelr.Core.Modules;

namespace Modelr.Modules.Playtest;

/// <summary>
/// Lets a game play itself many times at once, without graphics and faster than real time, and reports how it went: how the
/// runs ended, the game's own numbers, and every error. Each run is a process of its own, so one that crashes or freezes costs
/// only itself. Works with any game whose build follows <see cref="Contract"/>.
/// </summary>
public sealed class PlaytestModule : IModule
{
    /// <summary>Enough game time to load, start and get going, to find out before the long part whether it works.</summary>
    private const double TrialMinutes = 0.25;

    /// <summary>If this many fail before any works, the rest would too.</summary>
    private const int HopelessAfter = 5;

    /// <summary>So the Mac still answers.</summary>
    private const int LeftFree = 2;

    private const long MemoryForACopy = 2_000_000_000;

    public ModuleDescription Description { get; } = new("playtest", "Game playtest",
    [
        new("build", "Game build for playtests (zip)", InputType.File) { Required = true, Accepts = ["zip"] },
        new("name", "File name", InputType.Name) { Required = true, NameFrom = "build", NameSuffix = "-report" },
        new("scenario", "What to test, in the game's own words, such as: land=1 level=20", InputType.Text),
        new("runs", "How many runs", InputType.Integer) { Default = "8", Min = 1, Max = 10_000 },
        new("minutes", "Longest run, in minutes of the game", InputType.Number) { Default = "10", Min = 0.1, Max = 600 },
        new("copies", "At the same time (0 lets the Mac decide)", InputType.Integer) { Default = "0", Min = 0, Max = 64 },
        new("seed", "First seed (the same one plays the same way again)", InputType.Integer) { Default = "1", Min = 0, Max = 1_000_000_000 },
    ])
    { Makes = ["html", "zip"], Sharing = Sharing.MakesRoom, BesideNeedsBytes = 4_000_000_000 };

    public IReadOnlyList<IRequirement> Requirements { get; } = [];

    /// <summary>How long a run may get no further before it counts as frozen.</summary>
    internal TimeSpan Patience { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>How often it looks whether it may play more at a time again.</summary>
    internal TimeSpan LookAgain { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How many processors there are to play on.</summary>
    internal int Processors { get; set; } = Environment.ProcessorCount;

    /// <summary>
    /// How much the runs may keep, so that thousands of them can't fill the disk. After a stop the agent waits 30 seconds, and the
    /// games take some of those to end.
    /// </summary>
    internal KeptLimits KeptLimits { get; set; } = new(Run: 500_000_000, Job: 2_000_000_000, AfterStop: TimeSpan.FromSeconds(5));

    /// <summary>Makes the file that the kept files are packed into.</summary>
    internal Func<string, Stream> CreateKeptZip { get; set; } = File.Create;

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        GameBuild build = await GameBuild.UnpackAsync(run, run.Values.FilePath("build")!, cancellationToken).ConfigureAwait(false);
        var batch = new Batch(build, run.Values.Optional("scenario") ?? "", (int)run.Values.Integer("runs"), run.Values.Number("minutes"),
            (int)run.Values.Integer("seed"));
        bool repeatable = await TryOutAsync(run, batch, cancellationToken).ConfigureAwait(false);

        List<RunOutcome> done = [];
        using var kept = new KeptFiles(Path.Combine(run.WorkFolder, "kept.zip"), KeptLimits, CreateKeptZip, run.Say);
        var clock = Stopwatch.StartNew();
        try
        {
            await PlayAllAsync(run, batch, done, kept, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Also when it is canceled or too hot: hours of finished runs are worth keeping.
            if (done.Count > 0)
                Save(run, new Report(batch, [.. done.OrderBy(d => d.Seed)], repeatable, clock.Elapsed), kept);
        }
        int worked = done.Count(d => d.Result is not null);
        if (worked == 0)
            throw new ModuleFailedException($"None of the runs worked. The first problem: {done[0].Problem} The zip has what the game said.");
        run.Say($"{worked} of {batch.Runs} runs worked, in {Report.Time(clock.Elapsed)}.");
    }

    /// <summary>
    /// Plays the same short run twice: a problem shows in seconds rather than after hours, and it tells whether the same seed
    /// really gives the same run.
    /// </summary>
    private async Task<bool> TryOutAsync(IModuleRun run, Batch batch, CancellationToken cancellationToken)
    {
        run.Say("Trying it out with a short run...");
        var plan = new Plan(Contract.Version, batch.FirstSeed, Math.Min(TrialMinutes, batch.Minutes), batch.Scenario);
        RunOutcome[] tries = await Task.WhenAll(new[] { "trial-a", "trial-b" }.Select(name =>
            new GameRun(run, batch.Build, plan, Path.Combine(run.WorkFolder, name), Patience, _ => { }).PlayAsync(cancellationToken)))
            .ConfigureAwait(false);
        if (tries.FirstOrDefault(t => t.Result is null) is { } failed)
        {
            foreach (string line in failed.LastLines.TakeLast(40))
                run.Say(line);
            throw new ModuleFailedException("The game didn't get through a short first run. " + failed.Problem);
        }
        bool repeatable = tries[0].Result!.Fingerprint is { Length: > 0 } print && print == tries[1].Result!.Fingerprint;
        run.Say(repeatable ? "It works, and the same seed plays the same way."
            : "It works, but the same seed played differently the second time, so a run can't be repeated exactly.");
        return repeatable;
    }

    private async Task PlayAllAsync(IModuleRun run, Batch batch, List<RunOutcome> done, KeptFiles kept, CancellationToken cancellationToken)
    {
        int copies = Math.Min(Copies(run.Values.Integer("copies")), batch.Runs);
        run.Say($"Playing {batch.Runs} runs, {copies} at the same time.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using CancellationTokenRegistration hurry = stop.Token.Register(kept.HurryUp);
        int[] percents = new int[batch.Runs];
        List<Task<RunOutcome>> playing = [];
        int next = 0;
        int allowed = copies;
        try
        {
            while (next < batch.Runs || playing.Count > 0)
            {
                int cool = Cooler(copies, run.Heat), beside = Beside(copies, Processors, run.NeighborProcessors, run.AheadProcessors), now = Math.Min(cool, beside);
                if (now > allowed)
                    run.Say($"{now} at a time again.");
                else if (now < allowed)
                {
                    run.Say(cool <= beside ? $"The Mac is getting warm: {now} at a time until it cools down."
                        : $"Another job needs processors: {now} at a time for now.");
                }
                allowed = now;
                while (next < batch.Runs && playing.Count < allowed)
                    playing.Add(PlayOneAsync(next++));
                // Held back, it looks again now and then: there may be room long before a run ends.
                Task any = Task.WhenAny(playing);
                if (allowed < copies && next < batch.Runs)
                {
                    await Task.WhenAny(any, Task.Delay(LookAgain, stop.Token)).ConfigureAwait(false);
                    stop.Token.ThrowIfCancellationRequested(); // or it would go round and round while the games end
                }
                else
                    await any.ConfigureAwait(false);
                if (playing.Find(p => p.IsCompleted) is not { } finished)
                    continue;
                playing.Remove(finished);
                RunOutcome outcome = await finished.ConfigureAwait(false);
                done.Add(outcome);
                run.Say($"Run {done.Count} of {batch.Runs}, seed {outcome.Seed}: {outcome.Result?.Outcome ?? outcome.Problem}");
                if (done.Count >= HopelessAfter && done.All(d => d.Result is null))
                {
                    run.Say($"The first {done.Count} runs all failed, so the rest were left out.");
                    return;
                }
            }
        }
        finally
        {
            // Nothing may be left running, whichever way this ends.
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll((IEnumerable<Task>)playing).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            // Some may have finished just as the rest were stopped, while their files were being packed, say.
            foreach (Task<RunOutcome> finished in playing.Where(p => p.IsCompletedSuccessfully))
                done.Add(await finished.ConfigureAwait(false));
            // Canceled is expected here. One that wouldn't stop is not, and the agent has to hear of it.
            if (playing.FirstOrDefault(p => p.IsFaulted)?.Exception?.InnerException is { } problem)
                ExceptionDispatchInfo.Throw(problem);
        }

        async Task<RunOutcome> PlayOneAsync(int index)
        {
            var plan = new Plan(Contract.Version, batch.FirstSeed + index, batch.Minutes, batch.Scenario);
            string folder = Path.Combine(run.WorkFolder, $"run-{plan.Seed}");
            RunOutcome outcome;
            try
            {
                outcome = await new GameRun(run, batch.Build, plan, folder, Patience, percent => Show(index, percent))
                    .PlayAsync(stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await kept.AddAsync(plan.Seed, folder, cutOff: true).ConfigureAwait(false);
                Tidy(folder);
                throw;
            }
            await kept.AddAsync(plan.Seed, folder, cutOff: false).ConfigureAwait(false);
            Show(index, 100);
            Tidy(folder);
            return outcome;
        }

        void Show(int index, int percent)
        {
            lock (percents)
            {
                // Once all have started, fewer and fewer play: that would look like getting slower.
                if (next < batch.Runs && percent > percents[index])
                    run.Did((percent - percents[index]) / 100.0);
                percents[index] = percent;
                run.Progress((int)(percents.Sum(p => (long)p) / batch.Runs));
            }
        }
    }

    /// <summary>All but two processors, so the Mac still answers, unless there is too little memory for that many.</summary>
    private int Copies(long asked) => asked > 0 ? (int)asked
        : (int)Math.Max(1, Math.Min(Processors - LeftFree, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / MemoryForACopy));

    /// <summary>Fewer when it gets warm, so the agent doesn't have to stop everything when it gets hot.</summary>
    internal static int Cooler(int copies, int? heat) => heat switch
    {
        null or <= 0 => copies,
        1 => Math.Max(1, copies / 2),
        _ => 1,
    };

    /// <summary>
    /// Only as many as others leave processors for. The two that are always left free are enough for most short jobs. Behind an
    /// earlier playtest it takes just what that one doesn't use, but never less than one, so it gets on.
    /// </summary>
    internal static int Beside(int copies, int processors, double? neighbor, double? ahead)
    {
        if (neighbor is null && ahead is null)
            return copies;
        int free = processors - Math.Max(ahead is null ? 0 : LeftFree, (int)Math.Ceiling(neighbor ?? 0)) - (int)Math.Ceiling(ahead ?? 0);
        return Math.Clamp(free, 1, copies);
    }

    /// <summary>The answer is in memory and the kept files are packed by now, and the folders of thousands of runs would add up.</summary>
    private static void Tidy(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Still held open for a moment. The agent clears it with the rest when the job is over.
        }
    }

    private static void Save(IModuleRun run, Report report, KeptFiles kept)
    {
        string name = run.Values.Text("name");
        string zip = run.NewOutput(name, "zip");
        report = report with { Kept = kept.Summary };
        bool packed = kept.Finish(zip, archive => Fill(archive, report));
        // Asked again, because if that failed there are no kept files after all.
        report = report with { Kept = kept.Summary };
        foreach (string line in report.AboutKept())
            run.Say(line);

        string page = run.NewOutput(name, "html");
        File.WriteAllText(page, report.Html());
        run.Keep(page);

        if (!packed)
        {
            using ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            Fill(archive, report);
        }
        run.Keep(zip);
    }

    private static void Fill(ZipArchive archive, Report report)
    {
        Add(archive, "results.json", JsonSerializer.Serialize(report.Data(), Contract.Json));
        foreach (RunOutcome failed in report.Runs.Where(r => r.Result is null))
            Add(archive, $"seed-{failed.Seed}.log", failed.Problem + "\n\n" + string.Join('\n', failed.LastLines));
    }

    private static void Add(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }
}

/// <summary>What a job plays.</summary>
internal sealed record Batch(GameBuild Build, string Scenario, int Runs, double Minutes, int FirstSeed);
