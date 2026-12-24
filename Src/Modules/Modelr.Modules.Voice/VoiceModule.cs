using System.Globalization;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.Voice;

/// <summary>
/// A game character's line, in the voice of a short recording: several takes to choose from, each trimmed, given an
/// effect such as a monster's and brought to the same loudness, so lines made on different days sit together in a game.
/// </summary>
public sealed partial class VoiceModule : IModule
{
    private const string Qwen = "qwen3-tts-base", Chatterbox = "chatterbox-v3";
    private const int LongestLine = 500, LongestRecording = 30, ShortestRecording = 3;

    // On its own line: beside the word it is for, the check for secrets takes it for one.
    private const string SpeechCodesVersion = "e0c9886f0e1c35ae85b1f27277416fb19fc72bec";

    /// <summary>What both models take and make.</summary>
    private const int Rate = 24_000;

    /// <summary>How loud every line ends up, in LUFS: about what games use for speech.</summary>
    private const double Loudness = -18;

    private static readonly PythonEnvironment Python = new(Uv.Current, "mlx-audio", "3.12",
        context => Path.Combine(context.ModuleFolder, "Modelr.Modules.Voice.lock.txt"), 700_000_000);

    // The model files as they were on 2026-12-24.
    private static readonly HuggingFaceFiles QwenFiles = new("mlx-community/Qwen3-TTS-12Hz-1.7B-Base-bf16", "a6eb4f68e4b056f1215157bb696209bc82a6db48",
    [
        new("config.json", 5_317, "39ffdadc03c1a7c7f8116ee8830d6a577ac87039edcbd88759b4fcc4db272070"),
        new("generation_config.json", 245, "f1b90b4513f3b34c62851049e2492d7b4c5940daf1276f89c82b8ef04127f3aa"),
        new("merges.txt", 1_671_839, "599bab54075088774b1733fde865d5bd747cbcc7a547c5bc12610e874e26f5e3"),
        new("model.safetensors", 3_857_414_009, "81fb76175ff74e69be25fef2cc3e54f016df3034f1514c8e1c89da06a3510cff"),
        new("model.safetensors.index.json", 38_742, "f5bb337c2f77c5046024c7342ed8d6ade28fdfbab862baf9f13269743b920005"),
        new("preprocessor_config.json", 127, "efdde1022ea9d76928bf7a9cd53139138f5ba2e466e837f08f6105ab1af1c119"),
        new("speech_tokenizer/config.json", 2_336, "ee65bb901c876664ab8707c487157aa1a6ee57c65969b28fb5ec9dc211e68167"),
        new("speech_tokenizer/configuration.json", 76, "6bc26d64eb5024b4d1dab5a52371958b429256d6c9d59787f1f5294a54e0cebd"),
        new("speech_tokenizer/model.safetensors", 682_293_092, "836b7b357f5ea43e889936a3709af68dfe3751881acefe4ecf0dbd30ba571258"),
        new("speech_tokenizer/preprocessor_config.json", 234, "fcb3805e597e786d4067706e602f6688524640f8d3396790e2e09b5942fcbdfb"),
        new("tokenizer_config.json", 7_344, "dc3c31c3bdaedd5016382bb3cbe07323026775ad51f5a4fb564505992ae4a670"),
        new("vocab.json", 2_776_833, "ca10d7e9fb3ed18575dd1e277a2579c16d108e32f27439684afa0e10b1440910"),
    ], "Download Qwen3-TTS, 4.5 GB, under the Apache 2.0 license");

    private static readonly HuggingFaceFiles ChatterboxFiles = new("mlx-community/chatterbox-multilingual-v3", "03565773edd72e949572557597af8063bb49a18a",
    [
        new("Cangjie5_TC.json", 1_920_163, "7073fd9de919443ae88e0bd2449917a65fe54898a4413ed1edcc4b67f28bce8c"),
        new("config.json", 666, "b2097a15078624f41fcdaad9fc82f7b91ab0d39771aebc1af1775b0feaafe309"),
        new("model.safetensors", 2_711_113_780, "e702f2c441e040bd360e59a86c85d462539759d665e41cfd1938adadd74187a3"),
        new("tokenizer.json", 69_989, "69632f47220a788a52ce2661d096453c5655e9bf25289d89a8d832c46ee07dbf"),
    ], "Download Chatterbox, 2.7 GB, under the MIT license");

    /// <summary>mlx-audio would fetch this by itself, whatever version is newest, as it loads Chatterbox.</summary>
    private static readonly HuggingFaceFiles TokenizerFiles = new("mlx-community/S3TokenizerV2", SpeechCodesVersion,
    [
        new("config.json", 126, "8591fcc0eaae8c2bbfc69cf9d439933ecdf2d58cb9be63d00ce88736c4f2aa9d"),
        new("model.safetensors", 494_868_984, "928726bc1f206a613d36b8f49e297eae9c5593a21bf9b92ddfe2c23f85eb92cc"),
    ], "Download the speech tokenizer Chatterbox uses, 0.5 GB, under the Apache 2.0 license");

    private static readonly Homebrew Ffmpeg = new("ffmpeg", "ffmpeg", "Install ffmpeg with Homebrew, if it isn't there already");

    public ModuleDescription Description { get; } = new("voice", "Voice lines",
    [
        new("prompt", "What the character says", InputType.Text) { Required = true },
        new("name", "File name", InputType.Name) { Required = true },
        new("recording", "Voice to use: a clean recording of about 10 seconds, that you may use", InputType.File)
        {
            Required = true, Accepts = ["wav", "flac", "mp3"],
        },
        new("words", "The exact words in that recording (only for Qwen3-TTS, for a closer match)", InputType.Text),
        new("takes", "How many takes", InputType.Integer) { Default = "3", Min = 1, Max = 20 },
        new("intensity", "Intensity, from 0 (flat) to 1 (dramatic), only for Chatterbox", InputType.Number) { Default = "0.5", Min = 0, Max = 1 },
        new("effect", "Effect", InputType.Choice) { Choices = ["none", "deep", "monster", "ghost", "radio"], Default = "none" },
    ])
    {
        Makes = ["wav"],
        Models =
        [
            new(Qwen, "Qwen3-TTS 1.7B")
            {
                About = "Alibaba's voice model, for everyday lines such as townspeople's. It follows the recording's own mood, so use a recording for each.",
                Facts = [new("Size", Size(QwenFiles)), new("Makes", "WAV, 24 kHz mono"), new("License", "Apache 2.0"),
                    new("From", "mlx-community/Qwen3-TTS-12Hz-1.7B-Base-bf16")],
            },
            new(Chatterbox, "Chatterbox v3")
            {
                About = "Resemble AI's voice model, for bosses and other dramatic lines: its intensity can be turned up.",
                Facts = [new("Size", Size(ChatterboxFiles, TokenizerFiles)), new("Makes", "WAV, 24 kHz mono"), new("License", "MIT"),
                    new("From", "mlx-community/chatterbox-multilingual-v3")],
            },
        ],
    };

    public IReadOnlyList<IRequirement> Requirements { get; } = [Uv.Current, Python, Ffmpeg];

    public IReadOnlyList<IRequirement> ModelRequirements(string model) =>
        model == Chatterbox ? [ChatterboxFiles, TokenizerFiles] : [QwenFiles];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        string line = run.Values.Text("prompt");
        if (line.Length > LongestLine)
            throw new ModuleFailedException($"This line has {line.Length} characters, and {LongestLine} is the most at once. Put it on several lines.");
        bool chatterbox = run.Model == Chatterbox;
        string words = run.Values.Optional("words") ?? "";
        string recording = await RecordingAsync(run, cancellationToken).ConfigureAwait(false);
        string[] takes = [.. Enumerable.Range(1, (int)run.Values.Integer("takes")).Select(i => Path.Combine(run.WorkFolder, $"take-{i}.wav"))];

        var progress = new ProgressLines(run, steps: takes.Length);
        progress.Start();
        await StepAsync(run, new ProgramStart(Python.Python(run),
        [
            Path.Combine(run.ModuleFolder, "Modelr.Modules.Voice.py"), chatterbox ? "chatterbox" : "qwen",
            (chatterbox ? ChatterboxFiles : QwenFiles).Folder(run), chatterbox ? TokenizerFiles.Folder(run) : "", recording, words, line,
            $"{Random.Shared.Next(1_000_000)}", run.Values.Number("intensity").ToString(CultureInfo.InvariantCulture), .. takes,
        ])
        {
            // Everything it needs is here already: it must never download anything itself.
            Environment = new Dictionary<string, string?>(ToolFolders.PythonEnvironment(run)) { ["HF_HUB_OFFLINE"] = "1" },
        }, "The line couldn't be spoken", cancellationToken, said =>
        {
            if (progress.Read(said))
                run.Say(said);
        }).ConfigureAwait(false);

        int kept = 0;
        for (int i = 1; i <= takes.Length; i++)
            kept += await FinishAsync(run, takes[i - 1], i, cancellationToken).ConfigureAwait(false) ? 1 : 0;
        if (kept == 0)
            throw new ModuleFailedException("No take came out right. Try again, or use a cleaner recording of the voice.");
    }

    /// <summary>The recording as the models take it. One cut short wouldn't match its words, so a long one is refused.</summary>
    private static async Task<string> RecordingAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        string recording = Path.Combine(run.WorkFolder, "recording.wav");
        await FfmpegAsync(run, ["-v", "error", "-y", "-i", run.Values.FilePath("recording")!, "-t", $"{LongestRecording + 1}", "-map", "0:a:0",
            "-ac", "1", "-ar", $"{Rate}", "-c:a", "pcm_s16le", recording], "The recording couldn't be read", cancellationToken).ConfigureAwait(false);
        double seconds = new FileInfo(recording).Length / (2.0 * Rate);
        if (seconds is < ShortestRecording or > LongestRecording)
            throw new ModuleFailedException($"The recording should be from {ShortestRecording} to {LongestRecording} seconds long. About 10 is best.");
        return recording;
    }

    /// <summary>Trims a take, adds the effect and evens its loudness. False if there is nothing to keep.</summary>
    private static async Task<bool> FinishAsync(IModuleRun run, string take, int number, CancellationToken cancellationToken)
    {
        if (!File.Exists(take))
        {
            run.Say($"Take {number} rambled on or was empty, so it was left out.");
            return false;
        }
        string shaped = Path.ChangeExtension(take, ".shaped.wav");
        await FfmpegAsync(run, ["-v", "error", "-y", "-i", take, "-filter_complex", Filter(run.Values.Text("effect")), "-c:a", "pcm_f32le", shaped],
            "The take couldn't be trimmed", cancellationToken).ConfigureAwait(false);

        List<string> said = [];
        await FfmpegAsync(run, ["-i", shaped, "-af", "ebur128=framelog=quiet", "-f", "null", "-"], "The take couldn't be measured",
            cancellationToken, said.Add).ConfigureAwait(false);
        if (Measured(said) is not { } loudness || loudness < -60)
        {
            run.Say($"Take {number} came out silent, so it was left out.");
            return false;
        }
        string output = run.NewOutput($"{run.Values.Text("name")}-{number}", "wav");
        await FfmpegAsync(run, ["-v", "error", "-n", "-i", shaped, "-af", Invariant($"volume={Loudness - loudness:0.##}dB,alimiter=limit=0.89:level=false"),
            "-ar", $"{Rate}", "-c:a", "pcm_s16le", output], "The take couldn't be saved", cancellationToken).ConfigureAwait(false);
        run.Keep(output);
        return true;
    }

    /// <summary>
    /// Silence off both ends, then the effect. A lower voice is played slower and sped up again without changing its pitch
    /// back, which also makes the speaker sound bigger. Only filters every ffmpeg has.
    /// </summary>
    internal static string Filter(string effect)
    {
        const string Quiet = "silenceremove=start_periods=1:start_threshold=-50dB:detection=peak";
        const string Trim = $"[0]highpass=f=60,{Quiet},areverse,{Quiet},afade=t=in:d=0.02,areverse";
        return effect switch
        {
            "deep" => $"{Trim},{Lower(0.85)}",
            "monster" => $"{Trim},asplit[a][b];[a]{Lower(0.78)}[a1];[b]{Lower(0.55)},volume=0.7[b1];"
                + "[a1][b1]amix=inputs=2:normalize=0,aecho=0.8:0.6:45:0.25",
            "ghost" => $"{Trim},highpass=f=200,vibrato=f=4:d=0.15,aecho=0.8:0.75:90|180|320:0.5|0.35|0.25",
            "radio" => $"{Trim},highpass=f=400,lowpass=f=3200,acompressor=threshold=0.1:ratio=6",
            _ => Trim,
        };
    }

    private static string Lower(double pitch) => Invariant($"asetrate={Rate * pitch:0},aresample={Rate},atempo={1 / pitch:0.####}");

    /// <summary>The loudness of the whole file in LUFS, from the summary ffmpeg's ebur128 ends with, or null if it isn't there.</summary>
    internal static double? Measured(IEnumerable<string> lines) => lines.Select(line => Integrated().Match(line)).Where(m => m.Success)
        .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Cast<double?>().LastOrDefault();

    private static string Size(params HuggingFaceFiles[] files) => Invariant($"about {files.Sum(f => f.DownloadBytes) / 1e9:0.#} GB");

    private static Task FfmpegAsync(IModuleRun run, string[] arguments, string failure, CancellationToken cancellationToken, Action<string>? onLine = null) =>
        StepAsync(run, new ProgramStart(Ffmpeg.Program(run), ["-nostdin", .. arguments]), failure, cancellationToken, onLine);

    private static async Task StepAsync(IModuleRun run, ProgramStart program, string failure, CancellationToken cancellationToken,
        Action<string>? onLine = null)
    {
        int exit = await run.RunProgramAsync(program, cancellationToken, onLine).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"{failure} (it ended with {exit}). The lines above say why.");
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\s*I:\s*(-?\d+(?:\.\d+)?) LUFS")]
    private static partial Regex Integrated();
}
