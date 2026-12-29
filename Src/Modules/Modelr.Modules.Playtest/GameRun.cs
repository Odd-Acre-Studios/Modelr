using System.Globalization;
using System.Text.Json;
using Modelr.Core.Modules;

namespace Modelr.Modules.Playtest;

/// <summary>How one run ended: with a result, or with the reason there is none.</summary>
internal sealed record RunOutcome(int Seed, Result? Result, string? Problem)
{
    /// <summary>The last the game said, if something went wrong.</summary>
    public IReadOnlyList<string> LastLines { get; init; } = [];
}

/// <summary>Plays the game once, in its own process and its own folder, and always comes back with an answer.</summary>
internal sealed class GameRun(IModuleRun run, GameBuild build, Plan plan, string folder, TimeSpan patience, Action<int> progress)
{
    private const int LinesKept = 200;
    private const int GameSaysWhy = 3;

    private readonly Lock _gate = new();
    private readonly Queue<(string Line, string Words)> _lines = new();
    private int _percent = -1;
    private long _movedAt = Environment.TickCount64;
    private string? _reason;

    public async Task<RunOutcome> PlayAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        string planFile = Path.Combine(folder, "plan.json");
        await File.WriteAllTextAsync(planFile, JsonSerializer.Serialize(plan, Contract.Json), cancellationToken).ConfigureAwait(false);
        var program = new ProgramStart(build.Program,
            ["-batchmode", "-nographics", "-logFile", "-", "-playtest", planFile, "-playtest-out", folder])
        {
            WorkingFolder = Path.GetDirectoryName(build.Program),
            GivesWay = true,
        };

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<int> playing = run.RunProgramAsync(program, stop.Token, Read);
        try
        {
            // Even when canceled it waits for the program, which is being stopped, to be gone.
            while (await Task.WhenAny(playing, Task.Delay(250, CancellationToken.None)).ConfigureAwait(false) != playing)
            {
                if (!stop.IsCancellationRequested && Environment.TickCount64 - Interlocked.Read(ref _movedAt) > patience.TotalMilliseconds)
                    await stop.CancelAsync().ConfigureAwait(false);
            }
            return Ended(await playing.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(FormattableString.Invariant($"It froze: it got no further for {patience.TotalMinutes:0.#} minutes, so it was stopped."));
        }
    }

    private RunOutcome Ended(int exit)
    {
        if (_reason is not null || exit == GameSaysWhy)
            return Failed(_reason ?? "The game refused, without saying why.");
        if (exit != 0)
            return Failed($"The game crashed (it ended with {exit}).");
        string file = Path.Combine(folder, Contract.ResultName);
        if (!File.Exists(file))
            return Failed("The game ended without a result.");
        try
        {
            return JsonSerializer.Deserialize<Result>(File.ReadAllText(file), Contract.Json) is { } result
                ? new RunOutcome(plan.Seed, result, null)
                : Failed("The game's result is empty.");
        }
        catch (JsonException exception)
        {
            return Failed("The game's result can't be read: " + exception.Message);
        }
    }

    private RunOutcome Failed(string why)
    {
        lock (_gate)
            return new RunOutcome(plan.Seed, null, why) { LastLines = [.. _lines.Select(l => l.Line)] };
    }

    /// <summary>Called from two threads, one for each of the program's outputs.</summary>
    private void Read(string line)
    {
        lock (_gate)
        {
            Keep(line);
            if (!line.StartsWith(Contract.Ours, StringComparison.Ordinal))
                return;
            string said = line[Contract.Ours.Length..].Trim();
            if (After(said, "failed:") is { } why)
                _reason = why;
            else if (After(said, "progress ") is { } number && int.TryParse(number, CultureInfo.InvariantCulture, out int percent) && percent > _percent)
            {
                _percent = Math.Min(percent, 100);
                // Only getting further counts as alive: a stuck game can still have plenty to say.
                Interlocked.Exchange(ref _movedAt, Environment.TickCount64);
                progress(_percent);
            }
        }
    }

    /// <summary>A line that only differs in its numbers is kept once, or a warning in every frame would push out what matters.</summary>
    private void Keep(string line)
    {
        string words = string.Concat(line.Where(c => !char.IsAsciiDigit(c)));
        if (words.Length == 0 || _lines.Any(l => l.Words == words))
            return;
        _lines.Enqueue((line, words));
        if (_lines.Count > LinesKept)
            _lines.Dequeue();
    }

    private static string? After(string line, string start) =>
        line.StartsWith(start, StringComparison.Ordinal) ? line[start.Length..].Trim() : null;
}
