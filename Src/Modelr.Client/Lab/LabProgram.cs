using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Modelr.Client.Lab;

/// <summary>At least this much of a number.</summary>
public sealed record LabGoal(string Id, float Least);

/// <summary>One of a hero's numbers, such as life.</summary>
public sealed record LabNumber
{
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    public float Value { get; init; }

    public bool Percent { get; init; }

    /// <summary>One of the few that everybody wants to see.</summary>
    public bool Main { get; init; }

    public override string ToString() => Name;
}

/// <summary>How a bonus can roll on a piece.</summary>
public sealed record LabRoll(string Id, float Worst, float Best);

public sealed record LabQuestion(string Ask)
{
    public string Play { get; init; } = "";

    public LabHero? Hero { get; init; }

    public IReadOnlyList<LabGoal> Goals { get; init; } = [];

    public string? Type { get; init; }

    public int Level { get; init; }

    public JsonElement? Save { get; init; }
}

public sealed record LabAnswer
{
    /// <summary>Why there is no answer, or empty.</summary>
    public string Error { get; init; } = "";

    public LabHero? Hero { get; init; }

    public IReadOnlyList<LabNumber> Numbers { get; init; } = [];

    public IReadOnlyList<LabRoll> Rolls { get; init; } = [];

    /// <summary>What else a save has to wear.</summary>
    public IReadOnlyList<LabPiece> Spares { get; init; } = [];

    public int TalentPoints { get; init; }

    public int SkillPoints { get; init; }

    public int Changed { get; init; }

    public bool Met { get; init; }
}

/// <summary>Answers questions about a hero with the game's own rules.</summary>
public interface ILabProgram : IDisposable
{
    /// <summary>The answer, or one that says what went wrong. It never throws for what the program does.</summary>
    Task<LabAnswer> AskAsync(LabQuestion question, CancellationToken cancellationToken);
}

/// <summary>
/// The rules program that came with a build: one question a line in, one answer a line out. It stays open, as starting it takes
/// longer than answering. If it ends or hangs, the next question starts it again.
/// </summary>
public sealed class LabProgram(string path) : ILabProgram
{
    /// <summary>Starting included. Its slowest answers take well under a second.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);

    private readonly SemaphoreSlim _turn = new(1);
    private readonly StringBuilder _said = new();
    private Process? _process;
    private bool _closed;

    public async Task<LabAnswer> AskAsync(LabQuestion question, CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_closed)
                return new LabAnswer { Error = "Another build was opened." };
            string line = JsonSerializer.Serialize(question, LabJson.Options);
            return await ReplyAsync(line).ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }

    public void Dispose()
    {
        _closed = true;
        Stop();
    }

    /// <summary>Never given up half way for a newer question: its answer would then be taken for the next one's.</summary>
    private async Task<LabAnswer> ReplyAsync(string line)
    {
        try
        {
            Process process = _process is { HasExited: false } running ? running : Start();
            using var late = new CancellationTokenSource(Longest);
            await process.StandardInput.WriteLineAsync(line.AsMemory(), late.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(late.Token).ConfigureAwait(false);
            if (await process.StandardOutput.ReadLineAsync(late.Token).ConfigureAwait(false) is { } answer)
                return JsonSerializer.Deserialize<LabAnswer>(answer, LabJson.Options) ?? new LabAnswer { Error = "The build's rules program gave no answer." };
            await process.WaitForExitAsync(late.Token).ConfigureAwait(false);
            return Broken(Ending());
        }
        catch (OperationCanceledException)
        {
            return Broken("The build's rules program didn't answer in time.");
        }
        catch (JsonException)
        {
            return Broken("The build's rules program gave an answer that can't be read.");
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or Win32Exception)
        {
            return Broken(_said.Length > 0 ? Ending() : "The build's rules program couldn't be used: " + exception.Message);
        }
    }

    private Process Start()
    {
        _said.Clear();
        var start = new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        Process process = Process.Start(start) ?? throw new InvalidOperationException("it didn't start");
        process.ErrorDataReceived += (_, e) =>
        {
            lock (_said)
                _said.AppendLine(e.Data);
        };
        process.BeginErrorReadLine();
        return _process = process;
    }

    private string Ending()
    {
        string said;
        lock (_said)
            said = _said.ToString().Trim();
        // What Windows' dotnet host says when the runtime a program was made for isn't installed.
        return said.Contains("install or update .NET", StringComparison.OrdinalIgnoreCase)
            ? "This build's rules program needs the .NET 10 runtime on this PC. Get it from dotnet.microsoft.com, then choose the build again."
            : "The build's rules program stopped" + (said.Length > 0 ? ": " + said.Split('\n')[0].Trim() : ".");
    }

    private LabAnswer Broken(string why)
    {
        Stop();
        return new LabAnswer { Error = why };
    }

    private void Stop()
    {
        if (_process is not { } process)
            return;
        _process = null;
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // It has ended by itself.
        }
        process.Dispose();
    }
}
