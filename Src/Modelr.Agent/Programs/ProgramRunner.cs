using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Modelr.Core.Diagnostics;
using Modelr.Core.Modules;

namespace Modelr.Agent.Programs;

/// <summary>Something a job started wouldn't stop, so the computer may still be busy with it.</summary>
public sealed class ProgramsStuckException(string ids) : Exception("Couldn't stop process " + ids + ".");

/// <summary>
/// Runs a program and makes sure nothing it started outlives it. What it starts is noted while it runs, because a
/// process whose own parent has gone can't be traced back afterwards.
/// </summary>
/// <param name="network">What every program is told so its downloads go through the agent's speed limit.</param>
public sealed class ProgramRunner(DiagLog log, Func<IReadOnlyDictionary<string, string?>>? network = null)
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(10);

    public async Task<int> RunAsync(ProgramStart program, Action<string> onLine, CancellationToken cancellationToken, Action<int>? onStart = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using Process process = Start(network is null ? program : program with
        {
            // The module's own settings win: one that knows better can say so.
            Environment = new Dictionary<string, string?>(network().Concat(program.Environment).GroupBy(p => p.Key).Select(g => g.Last())),
        });
        onStart?.Invoke(process.Id);
        process.StandardInput.Close(); // nobody is there to answer a question
        Task output = Task.WhenAll(ReadAsync(process.StandardOutput, onLine), ReadAsync(process.StandardError, onLine));
        HashSet<ProcessIdentity> started = [];
        // Known on Windows even once it has ended, as it is still held here. Elsewhere it isn't, and isn't needed.
        var root = new ProcessIdentity(process.Id, OperatingSystem.IsWindows() ? process.StartTime : default);
        using var exited = new CancellationTokenSource();
        Task watching = WatchAsync(root, started, exited.Token);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await exited.CancelAsync().ConfigureAwait(false);
            await watching.ConfigureAwait(false);
            await StopAllAsync(process, root, started).ConfigureAwait(false);
            // Everything has stopped, so the output ends at once; the limit is only in case something else holds the pipe.
            if (await Task.WhenAny(output, Task.Delay(StopLimit, CancellationToken.None)).ConfigureAwait(false) == output)
                await output.ConfigureAwait(false);
        }
        return process.ExitCode;
    }

    private static Process Start(ProgramStart program)
    {
        // Measured on an M1 Max with every processor busy: ssh answered in 0.4 seconds rather than 2.3, for 1% less work done.
        // "nice", even at its lowest, changed nothing. It becomes the program itself, so its id and how it ends are the program's.
        bool givesWay = program.GivesWay && OperatingSystem.IsMacOS() && File.Exists(program.File);
        var start = new ProcessStartInfo(givesWay ? "/usr/sbin/taskpolicy" : program.File)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = program.WorkingFolder ?? "",
        };
        foreach (string argument in givesWay ? ["-c", "utility", program.File, .. program.Arguments] : program.Arguments)
            start.ArgumentList.Add(argument);
        foreach ((string name, string? value) in program.Environment)
        {
            if (value is null)
                start.Environment.Remove(name);
            else
                start.Environment[name] = value;
        }
        try
        {
            return Process.Start(start)!;
        }
        catch (Win32Exception exception)
        {
            throw new ModuleFailedException($"Couldn't start {Path.GetFileName(program.File)}: {exception.Message}");
        }
    }

    private static async Task ReadAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            onLine(line);
    }

    private static async Task WatchAsync(ProcessIdentity root, HashSet<ProcessIdentity> started, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Note(root, started);
            await Task.Delay(LookEvery, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private static void Note(ProcessIdentity root, HashSet<ProcessIdentity> started)
    {
        // From the ones already known too: one whose parent has gone can still start more.
        ProcessIdentity[] roots = [root, .. started.Where(p => p.IsRunning)];
        started.UnionWith(ProcessTable.Descendants(roots));
    }

    private async Task StopAllAsync(Process process, ProcessIdentity root, HashSet<ProcessIdentity> started)
    {
        bool leftBehind = process.HasExited;
        var clock = Stopwatch.StartNew();
        for (bool first = true; ; first = false)
        {
            // Windows still knows what an ended program started, so look once more for what came after the last look.
            if (!process.HasExited || OperatingSystem.IsWindows())
                Note(root, started);
            if (!process.HasExited)
                Kill(process);
            List<ProcessIdentity> left = [.. started.Where(p => p.IsRunning)];
            if (process.HasExited && left.Count == 0)
                return;
            if (first && leftBehind)
                log.ProgramsLeft(left.Count);
            foreach (ProcessIdentity identity in left)
                Kill(identity);
            if (clock.Elapsed > StopLimit)
            {
                string ids = string.Join(", ", left.Select(p => p.Id));
                log.ProgramsStuck(ids);
                throw new ProgramsStuckException(ids);
            }
            await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static void Kill(ProcessIdentity identity)
    {
        try
        {
            using Process process = Process.GetProcessById(identity.Id);
            if (process.StartTime == identity.Started)
                Kill(process);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // It went by itself.
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
            // Already going. StopAllAsync looks again, so one that really won't stop is still noticed.
        }
    }
}
