using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>
/// What the modules that make speech share: mlx-audio, running it, and finishing its takes so that lines made by any of
/// them, on any day, are trimmed and as loud as each other in a game.
/// </summary>
public static partial class Speech
{
    /// <summary>What the voice models take and make, in samples a second.</summary>
    public const int Rate = 24_000;

    /// <summary>The start of every take's filter: silence off both ends, and rumble too low to be a voice.</summary>
    public const string Trim = $"[0]highpass=f=60,{Quiet},areverse,{Quiet},afade=t=in:d=0.02,areverse";

    private const string Quiet = "silenceremove=start_periods=1:start_threshold=-50dB:detection=peak";

    /// <summary>How loud every take ends up, in LUFS: about what games use for speech.</summary>
    private const double Loudness = -18;

    /// <summary>Before the words in a recording's comment, so that no other file's comment is taken for them.</summary>
    private const string WordsMark = "Modelr words: ";

    // Named after the Kit, because the Kit's and every module's files share one folder.
    public static readonly PythonEnvironment Python = new(Uv.Current, "mlx-audio", "3.12",
        context => Path.Combine(context.ModuleFolder, "Modelr.Kit.Speech.lock.txt"), 700_000_000);

    public static readonly Homebrew Ffmpeg = new("ffmpeg", "ffmpeg", "Install ffmpeg with Homebrew, if it isn't there already");

    /// <summary>
    /// Runs a module's script in mlx-audio's Python, with the files to write last, and says how far it is by its
    /// "step 1/3" lines. The files it wrote may be fewer: a script leaves out a take that went wrong.
    /// </summary>
    public static async Task<IReadOnlyList<string>> SpeakAsync(IModuleRun run, string script, IReadOnlyList<string> arguments, int takes,
        CancellationToken cancellationToken)
    {
        string[] files = [.. Enumerable.Range(1, takes).Select(i => Path.Combine(run.WorkFolder, $"take-{i}.wav"))];
        var progress = new ProgressLines(run, steps: takes);
        progress.Start();
        await StepAsync(run, new ProgramStart(Python.Python(run), [Path.Combine(run.ModuleFolder, script), .. arguments, .. files])
        {
            // Everything it needs is here already: it must never download anything itself.
            Environment = new Dictionary<string, string?>(ToolFolders.PythonEnvironment(run)) { ["HF_HUB_OFFLINE"] = "1" },
        }, "The line couldn't be spoken", cancellationToken, said =>
        {
            if (progress.Read(said))
                run.Say(said);
        }).ConfigureAwait(false);
        return files;
    }

    /// <summary>Shapes each take with the filter, evens its loudness and keeps it. Returns how many there were to keep.</summary>
    /// <param name="words">The words spoken, to keep inside the file, for a recording to be used as a voice.</param>
    public static async Task<int> KeepAsync(IModuleRun run, IReadOnlyList<string> takes, string filter, CancellationToken cancellationToken,
        string? words = null)
    {
        int kept = 0;
        for (int i = 0; i < takes.Count; i++)
            kept += await FinishAsync(run, takes[i], i + 1, filter, words, cancellationToken).ConfigureAwait(false) ? 1 : 0;
        return kept;
    }

    private static async Task<bool> FinishAsync(IModuleRun run, string take, int number, string filter, string? words, CancellationToken cancellationToken)
    {
        if (!File.Exists(take))
        {
            run.Say($"Take {number} rambled on or was empty, so it was left out.");
            return false;
        }
        string shaped = Path.ChangeExtension(take, ".shaped.wav");
        await FfmpegAsync(run, ["-v", "error", "-y", "-i", take, "-filter_complex", filter, "-c:a", "pcm_f32le", shaped],
            "The take couldn't be trimmed", cancellationToken).ConfigureAwait(false);

        // Loudness is measured over 0.4 seconds at a time, so anything shorter, such as a grunt, would come out silent.
        // Five times in a row it is long enough, and its loudness stays the same.
        List<string> said = [];
        await FfmpegAsync(run, ["-i", shaped, "-af", "aloop=loop=4:size=2000000,ebur128=framelog=quiet", "-f", "null", "-"], "The take couldn't be measured",
            cancellationToken, said.Add).ConfigureAwait(false);
        if (Measured(said) is not { } loudness || loudness < -60)
        {
            run.Say($"Take {number} came out silent, so it was left out.");
            return false;
        }
        string output = run.NewOutput($"{run.Values.Text("name")}-{number}", "wav");
        string[] comment = words is null ? [] : ["-metadata", "comment=" + WordsMark + words];
        await FfmpegAsync(run, ["-v", "error", "-n", "-i", shaped,
            "-af", string.Create(CultureInfo.InvariantCulture, $"volume={Loudness - loudness:0.##}dB,alimiter=limit=0.89:level=false"),
            "-ar", $"{Rate}", "-c:a", "pcm_s16le", .. comment, output], "The take couldn't be saved", cancellationToken).ConfigureAwait(false);
        run.Keep(output);
        return true;
    }

    /// <summary>The words kept inside a recording that Modelr made, or null for any other.</summary>
    public static async Task<string?> WordsInAsync(IModuleRun run, string recording, CancellationToken cancellationToken)
    {
        List<string> said = [];
        await FfmpegAsync(run, ["-v", "error", "-i", recording, "-f", "ffmetadata", "-"], "The recording couldn't be read",
            cancellationToken, said.Add).ConfigureAwait(false);
        return Words(said);
    }

    /// <summary>From ffmpeg's list of what is in a file, where =, ;, # and \ have a \ before them.</summary>
    internal static string? Words(IEnumerable<string> lines)
    {
        const string Start = "comment=" + WordsMark;
        if (lines.FirstOrDefault(l => l.StartsWith(Start, StringComparison.Ordinal)) is not { } line)
            return null;
        var words = new StringBuilder();
        for (int i = Start.Length; i < line.Length; i++)
            words.Append(line[i] == '\\' && i + 1 < line.Length ? line[++i] : line[i]);
        return words.ToString();
    }

    public static Task FfmpegAsync(IModuleRun run, string[] arguments, string failure, CancellationToken cancellationToken, Action<string>? onLine = null) =>
        StepAsync(run, new ProgramStart(Ffmpeg.Program(run), ["-nostdin", .. arguments]), failure, cancellationToken, onLine);

    /// <summary>How much these files are to download, as a model's facts say it.</summary>
    public static string Size(params HuggingFaceFiles[] files) =>
        string.Create(CultureInfo.InvariantCulture, $"about {files.Sum(f => f.DownloadBytes) / 1e9:0.#} GB");

    /// <summary>The loudness of the whole file in LUFS, from the summary ffmpeg's ebur128 ends with, or null if it isn't there.</summary>
    internal static double? Measured(IEnumerable<string> lines) => lines.Select(line => Integrated().Match(line)).Where(m => m.Success)
        .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Cast<double?>().LastOrDefault();

    private static async Task StepAsync(IModuleRun run, ProgramStart program, string failure, CancellationToken cancellationToken,
        Action<string>? onLine)
    {
        int exit = await run.RunProgramAsync(program, cancellationToken, onLine).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"{failure} (it ended with {exit}). The lines above say why.");
    }

    [GeneratedRegex(@"^\s*I:\s*(-?\d+(?:\.\d+)?) LUFS")]
    private static partial Regex Integrated();
}
