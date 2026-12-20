using System.Globalization;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.Video;

/// <summary>
/// A 4 second clip from a prompt, optionally starting from a picture: LTX-2.5, 8-bit, through ltx-2-mlx. The same settings
/// as the old script's <c>video</c>. Its model needs a Hugging Face account that has agreed to Lightricks' license.
/// </summary>
public sealed partial class VideoModule : IModule
{
    private static readonly GitSource Source = new("ltx-2-mlx", "https://github.com/dgrauet/ltx-2-mlx.git",
        "b82b97e3d000e01361f8cfcb745244b15b89a521", "Get ltx-2-mlx v0.18.0 from GitHub, at the version that was checked", earlier: "ltx-2-mlx");

    private static readonly UvProject Python = new(Uv.Current, Source, "3.12", "ltx-2-mlx", 2_000_000_000);

    private static readonly Homebrew Ffmpeg = new("ffmpeg", "ffmpeg", "Install ffmpeg with Homebrew, if it isn't there already");

    // Every file, as the old script fetched them, at the version of 2026-08-28. Hugging Face only shows this model's
    // checksums to an account that has agreed to its terms, so they are read at setup, from that same version.
    private static readonly HuggingFaceFiles Models = new("dgrauet/ltx-2.5-mlx-q8", "746ca9aacb697d2c739f544d68b584214dedcc75",
    [
        new("LICENSE", 34_441),
        new("README.md", 2_410),
        new("audio_vae.safetensors", 106_510_732),
        new("chat_template.jinja", 17_466),
        new("connector.safetensors", 4_032_375_032),
        new("duration_head.safetensors", 3_808_466),
        new("embedded_config.json", 2_557),
        new("generation_config.json", 255),
        new("ltx-2.5-22b-distilled-lora-450-bf16.safetensors", 8_899_889_568),
        new("processor_config.json", 1_382),
        new("quantize_config.json", 213),
        new("spatial_upscaler_x2_v1_0.safetensors", 995_745_336),
        new("spatial_upscaler_x2_v1_0_config.json", 275),
        new("split_model.json", 1_028),
        new("temporal_upscaler_x2_v1_0.safetensors", 261_945_832),
        new("temporal_upscaler_x2_v1_0_config.json", 273),
        new("text_encoder.safetensors", 16_013_053_557),
        new("text_encoder_config.json", 4_377),
        new("tokenizer.json", 32_169_626),
        new("tokenizer_config.json", 2_749),
        new("transformer-dev.safetensors", 20_595_222_296),
        new("transformer-distilled.safetensors", 20_595_222_296),
        new("vae_decoder_av.safetensors", 834_306_032),
        new("vae_decoder_conv.safetensors", 814_351_176),
        new("vae_encoder_av.safetensors", 637_886_994),
        new("vae_encoder_conv.safetensors", 637_887_026),
        new("vocoder.safetensors", 258_315_824),
    ], "Download the LTX-2.5 model, 75 GB, under Lightricks' LTX-2 community license. It needs a free Hugging Face account that has agreed to it",
        needsAccount: true, earlier: context => ToolFolders.Earlier(context, "models", "ltx-2.5-mlx-q8"));

    public ModuleDescription Description { get; } = new("video", "Video",
    [
        new("prompt", "What happens", InputType.Text) { Required = true },
        new("name", "File name", InputType.Name) { Required = true, NameFrom = "picture" },
        new("picture", "Starting picture", InputType.File) { Accepts = ["png", "jpg", "jpeg"] },
    ])
    {
        Makes = ["mp4"],
        NeedsMemory = true,
        Models =
        [
            new("ltx-2-5-q8", "LTX-2.5, distilled")
            {
                About = "Lightricks' video model, converted for Apple's chips (MLX) in 8-bit. Starts from a description, or from a picture.",
                Facts = [new("Size", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"about {Models.Files.Sum(f => f.Bytes) / 1e9:0.#} GB")), new("Makes", "MP4, 97 frames at 24 a second (about 4 s), 768 x 512 or the starting picture's shape"),
                    new("License", "Lightricks' LTX-2 community license, agreed to on Hugging Face"), new("From", "dgrauet/ltx-2.5-mlx-q8")],
            },
        ],
    };

    public IReadOnlyList<IRequirement> Requirements { get; } = [Uv.Current, Source, Python, Ffmpeg, Models];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        string? picture = run.Values.FilePath("picture");
        (int width, int height) = picture is null ? (768, 512) : Frame(await SizeAsync(run, picture, cancellationToken).ConfigureAwait(false));
        string output = run.NewOutput(run.Values.Text("name"), "mp4");
        List<string> arguments =
        [
            "generate", "--distilled", "--model", Models.Folder(run), "--prompt", run.Values.Text("prompt"),
            "-W", $"{width}", "-H", $"{height}", "-f", "97", "--frame-rate", "24",
        ];
        if (picture is not null)
            arguments.AddRange(["--image", picture, "0", "1.0"]);
        arguments.AddRange(["-o", output]);

        Dictionary<string, string?> environment = ToolFolders.PythonEnvironment(run);
        environment["LTX2_COMPUTE_DTYPE"] = "float16";
        environment["PATH"] = Path.GetDirectoryName(Ffmpeg.Program(run)) + ":" + Environment.GetEnvironmentVariable("PATH");
        // Its "Denoising" bar runs once for each of its two stages, and its drawing of the video comes after.
        var progress = new ProgressLines(run, 0, 95, only: "Denoising", passes: [55, 45]);
        progress.Start();
        int exit = await run.RunProgramAsync(new ProgramStart(Python.Program(run), arguments) { Environment = environment }, cancellationToken,
            line =>
            {
                if (progress.Read(line))
                    run.Say(line);
            }).ConfigureAwait(false);
        if (exit != 0 || !File.Exists(output))
            throw new ModuleFailedException(exit != 0 ? $"The video couldn't be made (it ended with {exit}). The lines above say why." : "It finished, but made no video.");
        run.Say($"{width}x{height}");
        run.Keep(output);
    }

    /// <summary>Tall pictures make tall clips, square ones square, others wide: what the model was made for.</summary>
    internal static (int Width, int Height) Frame((int Width, int Height) picture) => picture switch
    {
        var (w, h) when w * 10 < h * 8 => (512, 768),
        var (w, h) when h * 10 >= w * 8 => (640, 640),
        _ => (768, 512),
    };

    /// <summary>A picture's size, from macOS's own sips.</summary>
    private static async Task<(int, int)> SizeAsync(IModuleRun run, string picture, CancellationToken cancellationToken)
    {
        int? width = null, height = null;
        await run.RunProgramAsync(new ProgramStart("/usr/bin/sips", ["-g", "pixelWidth", "-g", "pixelHeight", picture]), cancellationToken, line =>
        {
            if (Pixels().Match(line) is { Success: true } match)
            {
                int value = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                if (match.Groups[1].Value == "Width")
                    width = value;
                else
                    height = value;
            }
        }).ConfigureAwait(false);
        return width is > 0 && height is > 0 ? (width.Value, height.Value) : throw new ModuleFailedException("The starting picture doesn't look like a picture.");
    }

    [GeneratedRegex(@"pixel(Width|Height):\s*(\d+)")]
    private static partial Regex Pixels();
}
