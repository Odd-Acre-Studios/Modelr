using Modelr.Core.Api;

namespace Modelr.Client;

/// <summary>Updating the agent, and following it through its restart until the new version has proved itself.</summary>
public static class AgentUpdate
{
    private static readonly TimeSpan RestartLimit = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(1);

    /// <summary>A version on trial answers before it has proved itself. By now it must have.</summary>
    private static readonly TimeSpan Trial = TimeSpan.FromSeconds(12);

    private const int MostTries = 60;

    /// <param name="say">Told each step as it comes, and how it ended.</param>
    /// <returns>Whether the agent is now on the newest version.</returns>
    public static async Task<bool> RunAsync(AgentClient client, Action<string> say, CancellationToken cancellationToken)
    {
        UpdateView update = await client.InstallUpdateAsync(cancellationToken).ConfigureAwait(false);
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
                say(said = now);
            if (update.State == UpdateState.Restarting)
                restarting ??= DateTimeOffset.UtcNow;
            if (update.State == UpdateState.Idle || DateTimeOffset.UtcNow - restarting > RestartLimit)
                break;
            await Task.Delay(Between, cancellationToken).ConfigureAwait(false);
            try
            {
                update = await client.UpdateAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsAway(exception, cancellationToken) && (restarting is not null || said is not null))
            {
                restarting ??= DateTimeOffset.UtcNow; // it has stopped, to start as the new version
            }
        }
        if (update.Current != before)
        {
            await Task.Delay(Trial, cancellationToken).ConfigureAwait(false);
            update = await OnceBackAsync(client, cancellationToken).ConfigureAwait(false);
        }
        if (update.Current != before)
        {
            say($"Updated from {before} to {update.Current}.");
            return true;
        }
        if (update.Holdup is null && !update.Available)
        {
            say($"Already up to date ({update.Current}).");
            return true;
        }
        say($"Still on {update.Current}. " + (update.Holdup ?? "It took too long; see modelr status."));
        return false;
    }

    private static async Task<UpdateView> OnceBackAsync(AgentClient client, CancellationToken cancellationToken)
    {
        for (int tries = 0; ; tries++)
        {
            try
            {
                return await client.UpdateAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsAway(exception, cancellationToken) && tries < MostTries)
            {
                await Task.Delay(Between, cancellationToken).ConfigureAwait(false); // it failed after all, and is going back
            }
        }
    }

    /// <summary>Not answering, or not sensibly, as while it restarts.</summary>
    private static bool IsAway(Exception exception, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested && (exception is AgentException || AgentControl.IsLost(exception));
}
