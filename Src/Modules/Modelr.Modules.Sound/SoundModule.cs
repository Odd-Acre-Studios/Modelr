using System.Globalization;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.Sound;

/// <summary>
/// Sound effects or music: Stable Audio 3's larger model, made to the length asked for, then trimmed, leveled and, for a
/// loop, blended end to start with ffmpeg. The old script's <c>tools/sound</c>, without its smaller effects model.
/// </summary>
public sealed partial class SoundModule : IModule
{
    private const string Commit = "4007b6f2987bcb760626c2b4ae3e3541753984e9";
    private const int Longest = 360;

    private static readonly GitSource Source = new("stable-audio-3", "https://github.com/Stability-AI/stable-audio-3.git", Commit,
        "Get Stable Audio 3 from GitHub, at the version that was checked", earlier: "stable-audio-3");

    private static readonly PythonEnvironment Python = new(Uv.Current, "stable-audio-3", "3.11",
        context => Path.Combine(context.ModuleFolder, "Modelr.Modules.Sound.lock.txt"), 600_000_000,
        // The old script's Python, inside its copy: as it is, unless Modelr has since moved that code to another version.
        earlier: context => Source.IsEarlier(context)
            ? (Path.Combine(Source.Folder(context), "optimized", "mlx", ".venv", "bin", "python"), Source.Untouched(context))
            : null);

    // The model files Stable Audio 3's larger model needs to make sound, as they were on 2026-12-17.
    private static readonly HuggingFaceFiles Models = new("stabilityai/stable-audio-3-optimized", "30cb2644da54bfa63275d1bc7f1fa67fc718680f",
    [
        new("MLX/dit_medium_f16.npz", 2_907_300_946, "f9e5647ea3225818657d47d47ae4b34afa29c0568206ca89566c1a758944a38e"),
        new("MLX/same_l_decoder_f32.npz", 1_704_311_976, "84924be2122d3a20fce443f40b782d9cd88e8e73707476326003ac47659a2287"),
        new("MLX/t5gemma_f16.npz", 567_443_068, "8deb20489f36d9aec539f26c9c67321f99bc5fe300d470435ed6e76be4f16bbd"),
    ], "Download Stable Audio 3's model, 5.2 GB, under Stability AI's community license",
        earlier: context => EarlierModels(context));

    /// <summary>The old script let Hugging Face's own downloader keep these, in its cache: whichever version it has there.</summary>
    private static string? EarlierModels(IModuleContext context) =>
        ToolFolders.Earlier(context, "models", "hub", "models--stabilityai--stable-audio-3-optimized", "snapshots") is { } snapshots
            ? Directory.EnumerateDirectories(snapshots).FirstOrDefault(s => File.Exists(Path.Combine(s, "MLX", "dit_medium_f16.npz")))
            : null;

    private static readonly Homebrew Ffmpeg = new("ffmpeg", "ffmpeg", "Install ffmpeg with Homebrew, if it isn't there already");

    public ModuleDescription Description { get; } = new("sound", "Sound effects and music",
    [
        new("prompt", "What it sounds like", InputType.Text) { Required = true },
        new("name", "File name", InputType.Name) { Required = true },
        new("seconds", "Seconds", InputType.Integer) { Default = "3", Min = 1, Max = Longest },
        new("count", "How many versions", InputType.Integer) { Default = "4", Min = 1, Max = 20 },
        new("kind", "Kind", InputType.Choice) { Choices = ["effect", "music"], Default = "effect" },
        new("repeat", "Repeat", InputType.Choice) { Choices = ["once", "loop"], Default = "once" },
    ])
    {
        Makes = ["wav"],
        Sharing = Sharing.Beside,
        BesideNeedsBytes = 10_000_000_000,
        Models =
        [
            new("stable-audio-3-medium", "Stable Audio 3, medium")
            {
                About = "Stability AI's sound and music model, the version optimized for Apple's chips (MLX), with its medium generator.",
                Facts = [new("Size", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"about {Models.Files.Sum(f => f.Bytes) / 1e9:0.#} GB")), new("Makes", "WAV, up to " + Longest + " s"),
                    new("License", "Stability AI Community License"), new("From", "stabilityai/stable-audio-3-optimized")],
            },
        ],
    };

    public IReadOnlyList<IRequirement> Requirements { get; } = [Uv.Current, Source, Python, Models, Ffmpeg];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        bool effect = run.Values.Text("kind") == "effect", loop = run.Values.Text("repeat") == "loop";
        int seconds = (int)run.Values.Integer("seconds"), count = (int)run.Values.Integer("count");
        // The tags its makers recommend, unless the prompt already has its own.
        string prompt = run.Values.Text("prompt");
        if (!prompt.Contains("TrackType:", StringComparison.Ordinal))
            prompt = (effect ? "TrackType: SFX" : "TrackType: Music, VocalType: Instrumental") + ", " + prompt;
        int blend = loop ? (seconds >= 6 ? 2 : 1) : 0;
        string project = Path.Combine(Source.Folder(run), "optimized", "mlx");
        LinkModels(run, project);
        int seed = Random.Shared.Next(1_000_000);

        for (int i = 1; i <= count; i++)
        {
            // Each version has its share of the whole, and moves through it as the tool draws its bar.
            var progress = new ProgressLines(run, 100 * (i - 1) / count, 100 * i / count);
            progress.Start();
            string raw = Path.Combine(run.WorkFolder, "raw.wav"), cut = Path.Combine(run.WorkFolder, "cut.wav");
            await StepAsync(run, new ProgramStart(Python.Python(run),
                ["scripts/sa3_mlx.py", "--prompt", prompt, "--dit", "medium", "--decoder", "same-l", "--seconds", $"{seconds + blend}",
                 "--seed", $"{seed + i}", "--out", raw])
            {
                WorkingFolder = project,
                Environment = new Dictionary<string, string?>(ToolFolders.PythonEnvironment(run)) { ["HF_HUB_OFFLINE"] = "1" },
            }, "The sound couldn't be made", cancellationToken, line =>
            {
                if (progress.Read(line))
                    run.Say(line);
            }).ConfigureAwait(false);

            string[] inputs = loop ? ["-i", raw, "-i", raw] : ["-i", raw];
            await FfmpegAsync(run, ["-v", "error", "-y", .. inputs, "-filter_complex", Filter(effect, loop, blend), "-c:a", "pcm_f32le", cut],
                "The sound couldn't be trimmed", cancellationToken).ConfigureAwait(false);

            double? peak = await PeakAsync(run, cut, cancellationToken).ConfigureAwait(false);
            if (peak is null or < -45)
            {
                run.Say($"Number {i} came out silent, so it was left out.");
                continue;
            }
            // The loudest point just under the limit.
            string output = run.NewOutput($"{run.Values.Text("name")}-{i}", "wav");
            await FfmpegAsync(run, ["-v", "error", "-n", "-i", cut, "-af", Invariant($"volume={-1 - peak.Value:0.##}dB"), "-c:a", "pcm_s16le", output],
                "The sound couldn't be saved", cancellationToken).ConfigureAwait(false);
            run.Keep(output);
        }
    }

    /// <summary>
    /// Rumble too low to hear uses up the volume and leaves the rest faint: background loops lose more of it than one-off
    /// effects, which may need their thump. Effects come out mono with silence trimmed, which suits 3D sound in a game.
    /// </summary>
    internal static string Filter(bool effect, bool loop, int blend)
    {
        string low = loop && effect ? "highpass=f=100,highpass=f=100" : "highpass=f=25";
        string filter;
        if (loop)
        {
            filter = $"[0]{low},atrim=start={blend},asetpts=PTS-STARTPTS[a1];[1]{low},atrim=end={blend},asetpts=PTS-STARTPTS[b1];"
                + $"[a1][b1]acrossfade=d={blend}:c1=qsin:c2=qsin";
        }
        else if (effect)
        {
            const string Quiet = "silenceremove=start_periods=1:start_threshold=-50dB:detection=peak";
            filter = $"[0]{low},{Quiet},areverse,{Quiet},afade=t=in:d=0.02,areverse";
        }
        else
        {
            filter = $"[0]{low}";
        }
        return effect ? filter + ",aformat=channel_layouts=mono" : filter;
    }

    /// <summary>The loudest point in decibels, from ffmpeg's volumedetect, or null for silence.</summary>
    internal static double? Peak(IEnumerable<string> lines) => lines.Select(line => MaxVolume().Match(line)).Where(m => m.Success)
        .Select(m => double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double db) ? db : (double?)null)
        .LastOrDefault();

    private static async Task<double?> PeakAsync(IModuleRun run, string file, CancellationToken cancellationToken)
    {
        List<string> said = [];
        await run.RunProgramAsync(new ProgramStart(Ffmpeg.Program(run), ["-nostdin", "-i", file, "-af", "volumedetect", "-f", "null", "-"]),
            cancellationToken, said.Add).ConfigureAwait(false);
        return Peak(said);
    }

    /// <summary>Its runtime looks for the model files in its own folder: point those names at the shared copies.</summary>
    private static void LinkModels(IModuleRun run, string project)
    {
        foreach (string file in (string[])["MLX/dit_medium_f16.npz", "MLX/same_l_decoder_f32.npz", "MLX/t5gemma_f16.npz"])
        {
            string link = Path.Combine(project, "models", "mlx", Path.GetFileName(file));
            if (File.Exists(link))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            File.CreateSymbolicLink(link, Models.PathOf(run, file));
        }
    }

    private static Task FfmpegAsync(IModuleRun run, string[] arguments, string failure, CancellationToken cancellationToken) =>
        StepAsync(run, new ProgramStart(Ffmpeg.Program(run), ["-nostdin", .. arguments]), failure, cancellationToken);

    private static async Task StepAsync(IModuleRun run, ProgramStart program, string failure, CancellationToken cancellationToken,
        Action<string>? onLine = null)
    {
        int exit = await run.RunProgramAsync(program, cancellationToken, onLine).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"{failure} (it ended with {exit}). The lines above say why.");
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"max_volume:\s*(-?[\d.]+|-inf) dB")]
    private static partial Regex MaxVolume();
}
