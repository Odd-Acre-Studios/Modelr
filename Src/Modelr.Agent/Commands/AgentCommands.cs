using System.Net.Http.Json;
using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Agent.Commands;

/// <summary>
/// What you can type on the Mac, such as <c>modelr status</c>. Each asks the running agent, so it shows what is really
/// going on.
/// </summary>
internal sealed class AgentCommands(HttpClient http, TextWriter output)
{
    public const string Usage = """
        modelr status     the version, the queue, and what is keeping it from updating, if anything
        modelr health     live gauges; Ctrl+C to stop
        modelr check      look for a newer version now
        modelr update     look, and install a newer version if there is one
        modelr version    the installed version, even if the agent isn't running
        """;

    private static readonly TimeSpan UpdateLimit = TimeSpan.FromMinutes(3);

    public async Task<int> RunAsync(string command, CancellationToken cancellationToken)
    {
        try
        {
            switch (command)
            {
                case "status":
                    await StatusAsync(cancellationToken);
                    return 0;
                case "health":
                    await HealthAsync(cancellationToken);
                    return 0;
                case "check":
                    UpdateView found = await SendAsync("/update/check", cancellationToken);
                    Write(UpdateText.Lines(found, DateTimeOffset.UtcNow));
                    return found.Holdup is null ? 0 : 1;
                case "update":
                    return await UpdateAsync(cancellationToken);
                default:
                    await output.WriteLineAsync(Usage);
                    return command == "help" ? 0 : 2;
            }
        }
        catch (HttpRequestException)
        {
            await output.WriteLineAsync($"Version {AgentHost.Version} is installed, but it isn't answering.");
            await output.WriteLineAsync("If it was just started or updated, try again in a moment.");
            await output.WriteLineAsync("Its log is data/logs/agent.log, and anything from before it started is in data/logs/start.log.");
            return 1;
        }
    }

    private async Task StatusAsync(CancellationToken cancellationToken)
    {
        StatusView status = await GetAsync<StatusView>("/status", cancellationToken);
        JobsView jobs = await GetAsync<JobsView>("/jobs", cancellationToken);
        Write(UpdateText.Lines(status.Update, DateTimeOffset.UtcNow));
        await output.WriteLineAsync("Queue     " + (status.Queue.Paused ? "paused" : "running") + $", {jobs.Queued.Count} waiting"
            + (status.Queue.Reason is { } reason ? ". " + reason : ""));
        if (jobs.Running is { } running)
            await output.WriteLineAsync($"Running   {running.Job.Module}" + (running.Percent is { } percent ? $", {percent}%" : ""));
        if (jobs.Finished.FirstOrDefault(j => j.Job.State == JobState.Failed) is { } failed)
            await output.WriteLineAsync($"Failed    {failed.Job.Module}, last: {failed.Job.Message}");
    }

    private async Task HealthAsync(CancellationToken cancellationToken)
    {
        bool drawn = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            int limit = (await GetAsync<StatusView>("/status", cancellationToken)).HeatLimit;
            if ((await GetAsync<List<HealthReading>>("/health", cancellationToken)).LastOrDefault() is { } reading)
            {
                IReadOnlyList<string> lines = HealthText.Lines(reading, limit);
                if (Console.IsOutputRedirected)
                {
                    Write(lines);
                    return; // into a file or another program, once is enough
                }
                // Back to the top of the last drawing, then over it, clearing what was longer before.
                if (drawn)
                    await output.WriteAsync($"\u001b[{lines.Count}A");
                Write(lines.Select(line => line + "\u001b[K"));
                drawn = true;
            }
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<int> UpdateAsync(CancellationToken cancellationToken)
    {
        UpdateView update = await SendAsync("/update", cancellationToken);
        string before = update.Current;
        string? said = null;
        DateTimeOffset? restarting = null;
        while (true)
        {
            // A holdup that ends it is said at the end, not here too.
            string? now = UpdateText.State(update);
            if (update.State == UpdateState.WaitingForJob && update.Holdup is { } holdup)
                now += ". " + holdup;
            if (now is not null && now != said)
                await output.WriteLineAsync(said = now);
            if (update.State == UpdateState.Restarting)
                restarting ??= DateTimeOffset.UtcNow;
            if (update.State == UpdateState.Idle)
                break;
            if (DateTimeOffset.UtcNow - restarting > UpdateLimit)
                break;
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            try
            {
                update = await GetAsync<UpdateView>("/update", cancellationToken);
            }
            catch (HttpRequestException) when (restarting is not null || said is not null)
            {
                restarting ??= DateTimeOffset.UtcNow; // it has stopped, to start as the new version
            }
        }
        // A version on trial answers before it has proved itself, so look again once it must have.
        if (update.Current != before)
        {
            await Task.Delay(TimeSpan.FromSeconds(12), cancellationToken);
            for (int tries = 0; ; tries++)
            {
                try
                {
                    update = await GetAsync<UpdateView>("/update", cancellationToken);
                    break;
                }
                catch (HttpRequestException) when (tries < 60)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken); // it failed after all, and is going back
                }
            }
        }
        if (update.Current != before)
        {
            await output.WriteLineAsync($"Updated from {before} to {update.Current}.");
            return 0;
        }
        if (update.Holdup is null && !update.Available)
        {
            await output.WriteLineAsync($"Already up to date ({update.Current}).");
            return 0;
        }
        await output.WriteLineAsync($"Still on {update.Current}. " + (update.Holdup ?? "It took too long; see modelr status."));
        return 1;
    }

    private void Write(IEnumerable<string> lines)
    {
        foreach (string line in lines)
            output.WriteLine(line);
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken) =>
        (await http.GetFromJsonAsync<T>(path, ApiJson.Options, cancellationToken))!;

    private async Task<UpdateView> SendAsync(string path, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.PostAsync(path, null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UpdateView>(ApiJson.Options, cancellationToken))!;
    }
}
