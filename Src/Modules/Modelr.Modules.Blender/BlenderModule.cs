using System.IO.Compression;
using System.Text;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.Blender;

/// <summary>
/// Runs a person's own Blender script, with the folder it belongs to, and brings back every file it made or changed. Or renders
/// a .blend as it was set up. The script can be one written on Windows: it isn't asked to know where it runs.
/// </summary>
public sealed class BlenderModule : IModule
{
    /// <summary>More results than this come as one zip: a folder of them is easier to use than a list.</summary>
    private const int MostFiles = 40;

    private static readonly string[] Models = [".glb", ".gltf", ".fbx", ".obj", ".blend"];

    private const string Extensions = "extensions/blender_org", AssetFolder = "extensions/.user/blender_org/mpfb/data";
    private const string Assets = "https://files.makehumancommunity.org/asset_packs";

    private readonly string _blender;
    private readonly string? _graphics;

    public BlenderModule()
        : this(Kit.Blender.Instance.Program, OperatingSystem.IsMacOS() ? "METAL" : null)
    {
    }

    /// <summary>For tests, which have Blender somewhere else, or none.</summary>
    internal BlenderModule(string blender, string? graphics) => (_blender, _graphics) = (blender, graphics);

    public ModuleDescription Description { get; } = new("blender", "Blender",
    [
        new("files", "A script (.py), the folder it needs (zip), or a .blend to render", InputType.File) { Required = true, Accepts = ["py", "zip", "blend"], Folders = true },
        new("args", "What to give the script, one job per line. {out} is a folder for its results", InputType.Text),
        new("script", "Which script to run, when there are several, such as art/models/build.py", InputType.Text),
        new("name", "File name, for the preview and the zip", InputType.Name) { Required = true, NameFrom = "files" },
        new("results", "Results", InputType.Choice) { Choices = ["files", "zip"], Default = "files" },
        new("preview", "A picture of the models it makes", InputType.Choice) { Choices = ["yes", "no"], Default = "yes" },
    ])
    {
        Makes = ["glb", "fbx", "blend", "png", "zip", "whatever the script makes"],
        Sharing = Sharing.Beside,
        BesideNeedsBytes = 8_000_000_000,
    };

    // The add-ons as they were on 2026-12-29 at extensions.blender.org (GPL), and MakeHuman's asset packs (CC0).
    public IReadOnlyList<IRequirement> Requirements { get; } =
    [
        Kit.Blender.Instance,
        new BlenderFiles("mpfb-2.0.18", "https://extensions.blender.org/download/sha256:c075b3e9b94b8e5556a5f03f4653602d02ea306de08126e8f55ed6dee28a2dad/add-on-mpfb-v2.0.18.zip",
            "c075b3e9b94b8e5556a5f03f4653602d02ea306de08126e8f55ed6dee28a2dad", 45_956_992, Extensions + "/mpfb", "Download MPFB 2.0.18, the add-on that makes people"),
        new BlenderFiles("mixamo-rig-1.2.3", "https://extensions.blender.org/download/sha256:d90741d604fb85099aa84d82d9271f487f722d764b5962100174e6b333b0dc30/add-on-mixamo-rig-v1.2.3.zip",
            "d90741d604fb85099aa84d82d9271f487f722d764b5962100174e6b333b0dc30", 181_634, Extensions + "/mixamo_rig", "Download Mixamo Rig 1.2.3, the add-on for Mixamo's skeletons"),
        new BlenderFiles("mpfb-system-assets", Assets + "/makehuman_system_assets/makehuman_system_assets_cc0.zip",
            "b542127a8e25547c7c29c19f2d1d2adb9a664c80396ecd694095dbc8028a0107", 280_737_770, AssetFolder, "Download MPFB's skins, eyes, hair and clothes, 281 MB (CC0)"),
        new BlenderFiles("mpfb-clothes-materials", Assets + "/system_clothes_materials01/system_clothes_materials01_cc0.zip",
            "d99fdd8d393b46c545ad40ac6f1304c43dd47e215300e0021d740124b5cd05f5", 48_153_166, AssetFolder, "Download more materials for its clothes, 48 MB (CC0)"),
        new BlenderFiles("mpfb-hair-materials", Assets + "/system_hair_materials01/system_hair_materials01_cc0.zip",
            "bfdbbf3407a7877e2ad5bee211310709b51cc6203e73c90bbb2adf71375848fe", 86_848_462, AssetFolder, "Download more materials for its hair, 87 MB (CC0)"),
    ];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        Project project = Project.Open(run, _graphics);
        string name = run.Values.Text("name");
        bool scene = Path.GetExtension(project.Script) == ".blend";
        string[] arguments = scene
            ? ["-b", "--factory-startup", "--python-exit-code", "1", project.Script, "-P", Ours(run, "start"), "-P", Ours(run, "render"), "--", Path.Combine(project.Made, name + ".png")]
            : ["-b", "--factory-startup", "--python-exit-code", "1", "-P", Ours(run, "start"), "-P", project.Script, "--",
                .. Words(run.Values.Optional("args") ?? "").Select(w => w.Replace("{out}", project.Made, StringComparison.Ordinal))];
        var problem = new PythonProblem();
        var progress = new ProgressLines(run, only: "step ");
        int exit = await StartAsync(run, project.Folder, arguments, line =>
        {
            problem.Read(line);
            if (progress.Read(line))
                run.Say(line);
        }, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            // Not GameReady's rule: a person's script may end with any small number of its own.
            throw new ModuleFailedException(exit is < 0 or >= 128 ? $"Blender crashed (it ended with {exit}). The lines above are the last it said."
                : problem.Found is { } why ? "The script failed: " + why : $"Blender ended with {exit}. The lines above say why.");
        }

        IReadOnlyList<(string Path, string Place)> made = project.Changes();
        if (made.Count == 0 && !scene)
            throw new ModuleFailedException("The script finished, but made no files. Have it write into its own folder, or give it {out} as the folder to write to.");
        string[] models = [.. made.Select(m => m.Path).Append(scene ? project.Script : "").Where(p => Models.Contains(Path.GetExtension(p).ToLowerInvariant()))];
        if (run.Values.Text("preview") == "yes" && models.Length > 0)
            await PreviewAsync(run, name, models, cancellationToken).ConfigureAwait(false);
        Deliver(run, name, made);
    }

    /// <summary>A look at what was made. One that can't be made doesn't spoil a job that worked.</summary>
    private async Task PreviewAsync(IModuleRun run, string name, string[] models, CancellationToken cancellationToken)
    {
        string picture = run.NewOutput(name + "-preview", "png");
        run.Say("Making a preview...");
        int exit = await StartAsync(run, run.WorkFolder, ["-b", "--factory-startup", "--python-exit-code", "1", "-P", Ours(run, "preview"), "--", picture, .. models], line =>
        {
            if (line.StartsWith("[modelr]", StringComparison.Ordinal) || line.Contains("Error", StringComparison.Ordinal))
                run.Say(line);
        }, cancellationToken).ConfigureAwait(false);
        if (exit == 0 && File.Exists(picture))
            run.Keep(picture);
        else
            run.Say("There is no preview: Blender couldn't make one.");
    }

    private static void Deliver(IModuleRun run, string name, IReadOnlyList<(string Path, string Place)> made)
    {
        // Only a zip keeps a name with no ending, or the same name in two folders.
        bool zipped = made.Count > 0 && (run.Values.Text("results") == "zip" || made.Count > MostFiles || made.Any(m => !HasPlainEnding(m.Path)));
        if (!zipped)
        {
            foreach ((string path, _) in made)
            {
                string output = run.NewOutput(Path.GetFileNameWithoutExtension(path), Path.GetExtension(path)[1..]);
                File.Copy(path, output);
                run.Keep(output);
            }
            return;
        }
        string zip = run.NewOutput(name, "zip");
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach ((string path, string place) in made)
                archive.CreateEntryFromFile(path, place, CompressionLevel.Fastest);
        }
        run.Say($"{made.Count} files, in one zip.");
        run.Keep(zip);
    }

    private static bool HasPlainEnding(string path) => Path.GetExtension(path) is { Length: > 1 and < 12 } ending && ending.Skip(1).All(char.IsAsciiLetterOrDigit);

    private Task<int> StartAsync(IModuleRun run, string folder, string[] arguments, Action<string> onLine, CancellationToken cancellationToken) =>
        run.RunProgramAsync(new ProgramStart(_blender, arguments)
        {
            WorkingFolder = folder,
            Environment = new Dictionary<string, string?>
            {
                ["BLENDER_USER_RESOURCES"] = BlenderFiles.Home(run),
                ["APPDATA"] = BlenderFiles.Settings(run),
                ["PYTHONPATH"] = null,
                ["PYTHONHOME"] = null,
                ["PYTHONDONTWRITEBYTECODE"] = "1",
            },
        }, cancellationToken, onLine);

    private static string Ours(IModuleRun run, string which) => Path.Combine(run.ModuleFolder, $"Modelr.Modules.Blender.{which}.py");

    /// <summary>Splits as a terminal does: spaces part words, unless inside quotes.</summary>
    internal static IReadOnlyList<string> Words(string text)
    {
        List<string> words = [];
        var word = new StringBuilder();
        char quote = '\0';
        bool started = false;
        foreach (char c in text)
        {
            if (quote != '\0' ? c == quote : c is '"' or '\'')
            {
                quote = quote == '\0' ? c : '\0';
                started = true; // "" is a word too
            }
            else if (quote == '\0' && char.IsWhiteSpace(c))
            {
                if (started)
                    words.Add(word.ToString());
                word.Clear();
                started = false;
            }
            else
            {
                word.Append(c);
                started = true;
            }
        }
        if (started)
            words.Add(word.ToString());
        return words;
    }
}

/// <summary>
/// The last thing that went wrong in a script, from what Python says: where, and what. It is what is shown of a failed job, so
/// whoever wrote the script, a person or an agent, can put it right without reading all the output.
/// </summary>
internal sealed class PythonProblem
{
    private bool _reading;
    private string? _where;

    public string? Found { get; private set; }

    public void Read(string line)
    {
        if (line.StartsWith("Traceback (most recent call last)", StringComparison.Ordinal))
        {
            (_reading, _where) = (true, null);
        }
        else if (_reading && line.TrimStart() is var text && text.StartsWith("File \"", StringComparison.Ordinal) && text.Split('"') is [_, var file, var rest, ..])
        {
            _where = $"{Path.GetFileName(file.Replace('\\', '/'))}, {rest.TrimStart(',', ' ').Split(',')[0]}";
        }
        else if (_reading && line.Length > 0 && !char.IsWhiteSpace(line[0]))
        {
            (_reading, Found) = (false, _where is null ? line : $"{line} ({_where})");
        }
    }
}
