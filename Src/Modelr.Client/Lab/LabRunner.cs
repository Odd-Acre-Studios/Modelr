using System.Globalization;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;

namespace Modelr.Client.Lab;

/// <param name="Run">What was queued, even if something then went wrong. Null if nothing was.</param>
public sealed record LabSent(LabRun? Run, string? Problem);

/// <summary>Sends the Fight lab's setups to the Mac as playtests, and reads what comes back.</summary>
/// <param name="folder">Where the results are kept on this PC.</param>
public sealed class LabRunner(Making making, ResultKeeper keeper, AgentControl agent, TimeProvider time, string folder)
{
    /// <summary>Modelr's own module that plays a build.</summary>
    public const string Module = "playtest";

    /// <summary>What a fight takes on the Mac until one has been timed.</summary>
    private const double UsualSeconds = 3;

    private const double WithoutClock = 10;

    /// <summary>Every setup at every level is a job of its own.</summary>
    private const int MostJobs = 200;

    /// <summary>A build already sent, so asking again doesn't send it again.</summary>
    private FileChoice? _sent;

    /// <summary>How long it will take, in words.</summary>
    public static string Long(int fights, double? secondsAFight)
    {
        double minutes = fights * (secondsAFight ?? UsualSeconds) / 60;
        return minutes switch
        {
            < 1.5 => "about a minute",
            < 90 => string.Create(CultureInfo.InvariantCulture, $"about {minutes:0} minutes"),
            < 48 * 60 => string.Create(CultureInfo.InvariantCulture, $"about {minutes / 60:0.#} hours"),
            _ => string.Create(CultureInfo.InvariantCulture, $"about {minutes / 60 / 24:0} days"),
        };
    }

    /// <summary>Queues a job for every setup at every level. The first level's come first, so an answer is there early.</summary>
    public async Task<LabSent> StartAsync(AgentClient client, ModuleDescription module, LabBuild build, LabSetup setup, IReadOnlyList<LabPlan> plans,
        Action<string> say, CancellationToken cancellationToken)
    {
        LabGuide guide = build.Guide;
        double clock = setup.OnTime ? guide.ClockMinutes : 0;
        if (setup.Levels.Count * plans.Count > MostJobs)
            return new(null, $"{setup.Levels.Count * plans.Count} setups and levels together are too many: {MostJobs} is the most at once.");
        LabEntry[] entries = [.. setup.Levels.SelectMany(level => plans.Select((plan, i) =>
            new LabEntry(i, plan.Name, level) { X = plan.X, Scenario = LabPlans.Scenario(guide, setup, plan, level) }))];
        if (entries.Select(e => LabPlans.TooLong(e.Scenario)).FirstOrDefault(p => p is not null) is { } tooLong)
            return new(null, tooLong);
        var run = new LabRun
        {
            Build = build.Title,
            Ask = setup.Ask,
            Stepped = setup.Ask != LabAsk.Step || setup.Step is null ? ""
                : guide.Rules.FirstOrDefault(r => setup.Step.IsRule && r.Word == setup.Step.Id)?.Name ?? guide.Bonus(setup.Step.Id)?.Name ?? setup.Step.Id,
            StartedUtc = time.GetUtcNow(),
            // Once a win would be too late, there is nothing left to wait for.
            Longest = clock > 0 ? clock : guide.ClockMinutes > 0 ? guide.ClockMinutes * 2 : WithoutClock,
            Clock = clock,
            LevelName = guide.Level.Name,
            Entries = entries,
        };
        return await QueueAsync(client, module, build, run, setup.Fights, say, cancellationToken);
    }

    /// <summary>As many fights again for each setup, with other seeds.</summary>
    public Task<LabSent> MoreAsync(AgentClient client, ModuleDescription module, LabBuild build, LabRun run, Action<string> say,
        CancellationToken cancellationToken) => QueueAsync(client, module, build, run, run.Fights, say, cancellationToken);

    /// <summary>Takes in what has finished since. The same run if nothing has.</summary>
    public async Task<LabRun> CollectAsync(AgentClient client, JobsView jobs, LabRun run, LabGuide guide, CancellationToken cancellationToken)
    {
        HashSet<string> going = [.. jobs.Queued.Append(jobs.Running).OfType<JobView>().Select(j => j.Job.Id)];
        foreach (LabJob open in run.Jobs.Where(j => j.IsOpen && !going.Contains(j.Id)).ToList())
        {
            if (await EndedAsync(client, jobs, open.Id, cancellationToken) is not { } ended)
                run = run.With(open.Id, j => j with { Problem = "The Mac no longer knows this job." });
            else if (ended.Job.State is not (JobState.Queued or JobState.Running))
                run = await TakeAsync(client, ended, run, guide, cancellationToken);
        }
        return run;
    }

    /// <summary>Cancels what is still to be fought. What is back stays.</summary>
    public async Task<string?> StopAsync(LabRun run)
    {
        string? problem = null;
        // The last first: the Mac would otherwise start each next one only to have it canceled too.
        foreach (LabJob job in run.Jobs.Where(j => j.IsOpen).Reverse().ToList())
            problem = (await agent.CancelAsync(job.Id)).Problem ?? problem;
        return problem;
    }

    private static async Task<JobView?> EndedAsync(AgentClient client, JobsView jobs, string id, CancellationToken cancellationToken)
    {
        if (jobs.Finished.FirstOrDefault(j => j.Job.Id == id) is { } listed)
            return listed;
        try
        {
            // The list holds only the newest.
            JobDetailView job = await client.JobAsync(id, cancellationToken);
            return new JobView(job.Job, job.Percent, job.Results);
        }
        catch (AgentException)
        {
            return null;
        }
    }

    private async Task<LabRun> TakeAsync(AgentClient client, JobView ended, LabRun run, LabGuide guide, CancellationToken cancellationToken)
    {
        string id = ended.Job.Id;
        LabRun Failed(string why) => run.With(id, j => j with { Problem = why });
        if (ended.Job.State != JobState.Succeeded)
            return Failed(JobText.State(ended));
        if (ended.Results.FirstOrDefault(r => r.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) is not { } made)
            return Failed("It made no results.");
        string? path;
        try
        {
            FileView file = made with { JobId = made.JobId ?? id, Module = made.Module ?? Module };
            path = (await keeper.SaveAsync(client, file, cancellationToken)).Path;
        }
        catch (Exception exception) when (exception is AgentException or UnauthorizedAccessException)
        {
            return Failed("Its results couldn't be saved: " + exception.Message);
        }
        if (path is null)
            return Failed("Its results were removed.");
        try
        {
            LabScore score = await Task.Run(() => LabScore.Read(path, guide, run.Clock), cancellationToken);
            return score.Fights == 0 ? Failed("None of its fights worked. The Queue page has the reason.") : run.With(id, j => j with { Score = score });
        }
        catch (Exception exception) when (exception is InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException or IOException)
        {
            return Failed("Its results can't be read: " + exception.Message);
        }
    }

    private async Task<LabSent> QueueAsync(AgentClient client, ModuleDescription module, LabBuild build, LabRun run, int fights,
        Action<string> say, CancellationToken cancellationToken)
    {
        FileChoice file = await SendableAsync(client, build.Path, cancellationToken);
        var queued = new List<LabEntry>();
        string? problem = null;
        foreach ((int i, LabEntry entry) in run.Entries.Index())
        {
            if (problem is not null)
            {
                queued.Add(entry);
                continue;
            }
            say($"Sending setup {i + 1} of {run.Entries.Count}...");
            MakeOutcome made = await making.MakeAsync(client, new MakeRequest(module)
            {
                Files = new Dictionary<string, FileChoice> { ["build"] = file },
                Values = new Dictionary<string, string>
                {
                    ["name"] = Names.FromPrompt($"lab {entry.Level} {entry.Name}") ?? "lab",
                    ["scenario"] = entry.Scenario,
                    ["runs"] = Number(fights),
                    ["minutes"] = run.Longest.ToString(CultureInfo.InvariantCulture),
                    ["seed"] = Number(LabRun.FirstSeed + run.Fights),
                },
                SaveTo = folder,
                Remember = false,
            }, say, cancellationToken);
            queued.Add(entry with { Jobs = [.. entry.Jobs, .. made.Queued.Select(q => new LabJob(q.Job.Id))] });
            if (made.IsProblem)
                problem = made.Fields.Count > 0 ? string.Join(" ", made.Fields.Values) : made.SaveToProblem ?? made.Message;
        }
        bool any = queued.Zip(run.Entries).Any(e => e.First.Jobs.Count > e.Second.Jobs.Count);
        return new(any ? run with { Entries = queued, Fights = run.Fights + fights } : null, problem);
    }

    /// <summary>The build, as sent before if the Mac still has it.</summary>
    private async Task<FileChoice> SendableAsync(AgentClient client, string path, CancellationToken cancellationToken)
    {
        if (_sent?.OnPc != path)
            _sent = FileChoice.Pc(path);
        else if (_sent.OnMac is { } there && (await client.FilesAsync(cancellationToken)).All(f => f.Id != there.Id))
            _sent.Unsent();
        return _sent;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
