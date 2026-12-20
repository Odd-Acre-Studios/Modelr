using System.Globalization;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.Model;

/// <summary>
/// A textured 3D model (.glb) from a picture: its background removed with BiRefNet, then built by Pixal3D through
/// pixal3d.cpp. The same steps and settings as the old script's <c>model</c>, which keeps the picture without its
/// background as a result too.
/// </summary>
public sealed partial class ModelModule : IModule
{
    private const string Revision = "46d399ac986f45a0d7f5b1ca5058614d8729a131";

    private static readonly Homebrew Cmake = new("cmake", "cmake", "Install cmake with Homebrew, if it isn't there already");
    private static readonly Homebrew Ninja = new("ninja", "ninja", "Install ninja with Homebrew, if it isn't there already");

    private static readonly GitSource Source = new("pixal3d.cpp", "https://github.com/raven38/pixal3d.cpp.git",
        "c89126d7c8daabcd7635c73bc826e33107bcd038", "Get pixal3d.cpp from GitHub, at the version that was checked", withSubmodules: true, earlier: "pixal3d-cpp");

    private static readonly CMakeBuild Program = new(Source, "trellis-cli",
        ["-DGGML_METAL=ON", "-DGGML_METAL_EMBED_LIBRARY=ON", "-DTRELLIS_WEBP=OFF"], Cmake, Ninja, "Build pixal3d.cpp (a few minutes)");

    // Its model set as it was on 2026-12-17: MIT, apart from dinov3.gguf, which is under Meta's DINOv3 license.
    private static readonly HuggingFaceFiles Models = new("raven38/pixal3d-sv-q8_0-v1", Revision,
    [
        new("pixal3d-models.json", 2_522, "e127c0f70e6dc43c07b4c1afc896a7e14353e5c2e7aa6ce0fd82406a6a94c61e"),
        new("LICENSE.md", 2_129, "95774b0e9d74792a64ddbbd4c51388ea0df1c1a77f8fff0ebce7cb812822dbad"),
        new("MIT_LICENSE.md", 1_566, "8a37ac9d3587a7cec9bd64fe9043482de7ad53a461532faa3a9f4840cf3f7e59"),
        new("DINOV3_LICENSE.md", 7_503, "25d122eb8f5b880fd23c736fb6ea8018ee45c12237e00b8a86d14c653904999e"),
        new("dinov3.gguf", 323_657_920, "0dd4ffd4b46a248f5b7d49c35275d68461fbf73f57ddb4c1fa8afb4f7bb45a0d"),
        new("pixal3d_naf.gguf", 1_334_656, "c4f6cd80e94c8d120360ba50a3633322e6ecce0163966e3b7650b24f99c18569"),
        new("pixal3d_ss_flow_sv.gguf", 1_426_559_744, "75eeb538c5485e02f091d1fc8a55c8132035076a4e01b7e9607883deff3852c4"),
        new("ss_dec.gguf", 147_379_392, "2790b5eecb261cc877d9bf175ce2bd6dd48cd65be8c042c5f5bc023dfca01cf7"),
        new("pixal3d_shape_flow_512_sv.gguf", 1_476_761_760, "13f5df430ca49e6011827a3eeb208f047bdbad1fd4e52549809eaab63b83e19e"),
        new("pixal3d_shape_flow_1024_sv.gguf", 1_476_761_760, "7cb1ecb189719edbbb991d16271ad0f8ab8bf54154df7795830aadba27f0efae"),
        new("shape_dec.gguf", 881_361_568, "0de7c7a675022dd8696d526a9279e5a50b2a35c8a79452f434a72dc53d40f169"),
        new("pixal3d_tex_flow_1024_sv.gguf", 1_476_813_984, "06ef23d3badafc6f8ffcecebbc2bd0297461852b6c125dc4448f80d78040ee17"),
        new("tex_dec.gguf", 881_344_576, "88b4fced46455e02f316664d5c43584a311921dd9a1cdc1b7b7d981cca9214d4"),
    ], "Download the Pixal3D model, 8.1 GB, mostly MIT licensed; its image encoder is under Meta's DINOv3 license",
        earlier: context => ToolFolders.Earlier(context, "models", "pixal3d-sv"));

    private static readonly HuggingFaceFiles BackgroundRemover = new("ilintar/trellis2-gguf", "a57397bd3d351599d9729fc144b3f87c3f87d65b",
        [new("q8/birefnet.gguf", 882_749_024, "10c5dd4dcac904cf81c9a16180eb66f167dd52ab55867f54a44567b0b2babbc1")],
        "Download BiRefNet, which removes backgrounds, 0.9 GB", earlier: context => ToolFolders.Earlier(context, "models", "birefnet"));

    public ModuleDescription Description { get; } = new("model", "Picture to 3D model",
    [
        new("picture", "Picture", InputType.File) { Required = true, Accepts = ["png", "jpg", "jpeg"] },
        new("name", "File name", InputType.Name) { Required = true, NameFrom = "picture" },
    ])
    {
        Makes = ["glb", "png"],
        NeedsMemory = true,
        Models =
        [
            new("pixal3d-sv", "Pixal3D, single view")
            {
                About = "Turns one picture into a textured 3D model, with BiRefNet cutting out the background first. Run with pixal3d.cpp, 8-bit.",
                Facts = [new("Size", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"about {Models.Files.Sum(f => f.Bytes) / 1e9:0.#} GB")), new("Makes", "GLB, 1024 shape resolution"),
                    new("License", "MIT, apart from its image encoder (Meta's DINOv3 license)"), new("From", "raven38/pixal3d-sv-q8_0-v1")],
            },
        ],
    };

    public IReadOnlyList<IRequirement> Requirements { get; } =
        [AppleCompiler.Instance, Cmake, Ninja, Source, Program, Models, BackgroundRemover];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        string models = ModelFolder(run);
        string name = run.Values.Text("name");

        // Removing the background is quick; building the model is most of the wait.
        new ProgressLines(run, 0, 10).Start();
        run.Say("Removing the background");
        string cut = Path.Combine(run.WorkFolder, "cut.glb");
        await StepAsync(run, [run.Values.FilePath("picture")!, cut, "--bg-only", "--bg-removal", "birefnet", "--models", models, "--require-gpu"],
            "The background couldn't be removed", cancellationToken).ConfigureAwait(false);
        string cutout = Path.Combine(run.WorkFolder, "cut_cutout.png");
        if (!File.Exists(cutout))
            throw new ModuleFailedException("The background remover finished, but made no picture.");
        string picture = run.NewOutput(name + "-cutout", "png");
        File.Move(cutout, picture);
        run.Keep(picture);

        run.Progress(10);
        run.Say("Building the 3D model");
        var passes = new FlowPasses(run);
        string output = run.NewOutput(name, "glb");
        await StepAsync(run,
        [
            "--sv-image", picture, "--models", models, "--pixal3d-weights", "sv", "--res", "1024", "--fov", "0.3490658503988659",
            "--gss", "10", "--seed", "42", "--require-gpu", output,
        ], "The 3D model couldn't be made", cancellationToken, passes.Read).ConfigureAwait(false);
        run.Keep(output);
    }

    /// <summary>pixal3d.cpp looks for every model file in one folder, so the background remover is linked in beside the rest.</summary>
    private static string ModelFolder(IModuleRun run)
    {
        string folder = Path.GetDirectoryName(Models.PathOf(run, "dinov3.gguf"))!;
        string link = Path.Combine(folder, "birefnet.gguf");
        if (!File.Exists(link))
            File.CreateSymbolicLink(link, BackgroundRemover.PathOf(run, "q8/birefnet.gguf"));
        return folder;
    }

    private static async Task StepAsync(IModuleRun run, string[] arguments, string failure, CancellationToken cancellationToken,
        Action<string>? onLine = null)
    {
        // TRELLIS_FA_FAST is the tool's own advice for M1 chips.
        int exit = await run.RunProgramAsync(new ProgramStart(Program.Program(run), arguments)
        {
            WorkingFolder = run.WorkFolder,
            Environment = new Dictionary<string, string?> { ["TRELLIS_FA_FAST"] = "1" },
        }, cancellationToken, onLine).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"{failure} (it ended with {exit}). The lines above say why.");
    }

    /// <summary>
    /// pixal3d.cpp's progress: "[flow] [####........]  3/12 ..." for each of its four passes (overall shape, rough shape,
    /// detailed shape, texture), each starting again from 0. The detailed shape is most of the wait, so it has most of the bar.
    /// </summary>
    internal sealed partial class FlowPasses(IModuleRun run)
    {
        private static readonly int[] Shares = [5, 15, 55, 15];

        private int _pass = -1;

        public void Read(string line)
        {
            run.Say(line);
            if (Flow().Match(line) is not { Success: true } flow)
                return;
            int done = int.Parse(flow.Groups[1].Value, CultureInfo.InvariantCulture), steps = int.Parse(flow.Groups[2].Value, CultureInfo.InvariantCulture);
            if (done == 0)
                _pass = Math.Min(_pass + 1, Shares.Length - 1);
            int start = 10 + Shares[..Math.Max(0, _pass)].Sum();
            run.Progress(start + (Shares[Math.Max(0, _pass)] * done / Math.Max(1, steps)));
        }

        [GeneratedRegex(@"\[flow\] \[[#.]+\]\s+(\d+)/(\d+)")]
        private static partial Regex Flow();
    }
}
