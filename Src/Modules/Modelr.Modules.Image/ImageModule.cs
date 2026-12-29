using System.Globalization;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.Image;

/// <summary>
/// A 1024 by 1024 picture from a prompt: FLUX.2 [klein] 4B, through mflux, in four steps. The same settings as the old
/// script's <c>image</c>, which were tried on the Mac.
/// </summary>
public sealed partial class ImageModule : IModule
{
    private static readonly PythonTool Mflux = new(Uv.Current, "mflux", "0.24.0", "3.12", "mflux-generate-flux2",
        ". The first picture also downloads its model, about 15 GB", 17_000_000_000);

    private const int Steps = 4;

    public ModuleDescription Description { get; } = new("image", "Image",
    [
        new("prompt", "What you want to see", InputType.Text) { Required = true },
        new("name", "File name", InputType.Name) { Required = true },
    ])
    {
        Makes = ["png"],
        Sharing = Sharing.Beside,
        BesideNeedsBytes = 20_000_000_000,
        Models =
        [
            new("flux2-klein-4b", "FLUX.2 klein 4B")
            {
                About = "Black Forest Labs' small, fast picture model, run with mflux in 8-bit at 4 steps.",
                Facts = [new("Size", "about 15 GB, downloaded with the first picture"), new("Makes", "1024 x 1024 PNG"),
                    new("License", "Apache 2.0"), new("From", "black-forest-labs/FLUX.2-klein-4B")],
            },
        ],
    };

    public IReadOnlyList<IRequirement> Requirements { get; } = [Uv.Current, Mflux];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        string output = run.NewOutput(run.Values.Text("name"), "png");
        Dictionary<string, string?> environment = ToolFolders.PythonEnvironment(run);
        environment["MFLUX_CACHE_DIR"] = Path.Combine(ToolFolders.Cache(run), "mflux");
        var program = new ProgramStart(Mflux.Program(run),
        [
            "--model", run.Model ?? "flux2-klein-4b", "-q", "8", "--steps", $"{Steps}", "--compute-precision", "float16",
            "--width", "1024", "--height", "1024", "--prompt", run.Values.Text("prompt"), "--output", output,
        ])
        { Environment = environment };

        // Its progress bar redraws one line many times a second: each step is shown once.
        var progress = new ProgressLines(run, steps: Steps);
        int exit = await run.RunProgramAsync(program, cancellationToken, line =>
        {
            if (progress.Read(line))
                run.Say(line);
        }).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"mflux didn't make the picture (it ended with {exit}). The lines above say why.");
        run.Keep(output);
    }
}
