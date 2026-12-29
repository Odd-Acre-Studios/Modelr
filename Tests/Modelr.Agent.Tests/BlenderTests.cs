using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Modelr.Core.Modules;
using Modelr.Modules.Blender;

namespace Modelr.Agent.Tests;

/// <summary>A person's own Blender scripts: with a stand-in for Blender, and for real wherever MODELR_BLENDER names one.</summary>
public sealed class BlenderTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(TestAgent.NewFolder()).FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string? RealBlender => Environment.GetEnvironmentVariable("MODELR_BLENDER") is { Length: > 0 } path && File.Exists(path) ? path : null;

    [Fact]
    public async Task WhatAScriptMakesOrChangesComesBackAndNothingElse()
    {
        string zip = Zip(("art/build.py", "x"), ("art/kit.py", "x"), ("Assets/old.fbx", "old"), ("Assets/same.fbx", "same"));
        var run = new Run(_root, zip) { Script = "art\\build.py", Args = "barrel \"two words\" {out}/sheet.png" };
        run.Blender = start =>
        {
            File.WriteAllText(Path.Combine(start.WorkingFolder!, "Assets", "old.fbx"), "changed");
            File.WriteAllText(Path.Combine(start.WorkingFolder!, "art", "kit.pyc"), "left behind");
            File.WriteAllText(start.Arguments[^1], "a picture");
            return 0;
        };
        await Module().RunAsync(run, Token);

        run.Started[0].Arguments.SkipWhile(a => a != "--").Skip(1).Take(2).Should().Equal("barrel", "two words");
        run.Started[0].Arguments.Should().Contain(Path.Combine(run.Started[0].WorkingFolder!, "art", "build.py"));
        run.Kept.Should().Equal("barrel-preview.png", "sheet.png", "old.fbx");
        run.Started[1].Arguments[^1].Should().EndWith("old.fbx", "only models are shown in the preview");
    }

    [Fact]
    public async Task AsAZipEachFileKeepsItsPlaceSoItCanBeUnpackedOverTheProject()
    {
        var run = new Run(_root, Zip(("art/build.py", "x"), ("Assets/a/one.fbx", "x"))) { Results = "zip", Preview = "no" };
        run.Blender = start =>
        {
            File.WriteAllText(Path.Combine(start.WorkingFolder!, "Assets", "a", "one.fbx"), "new one");
            File.WriteAllText(Path.Combine(start.WorkingFolder!, "Assets", "two"), "it has no ending");
            return 0;
        };
        await Module().RunAsync(run, Token);
        run.Kept.Should().Equal("barrel.zip");
        using ZipArchive back = ZipFile.OpenRead(Path.Combine(run.WorkFolder, "barrel.zip"));
        back.Entries.Select(e => e.FullName).Should().Equal("Assets/a/one.fbx", "Assets/two");
    }

    [Theory]
    [InlineData(null, "Say which script to run. There are: a.py, b/c.py")]
    [InlineData("b/d.py", "There is no b/d.py in what was sent. There are: a.py, b/c.py")]
    [InlineData("../../outside.py", "There is no ../../outside.py in what was sent*")]
    public async Task AScriptThatCantBeFoundSaysWhichThereAre(string? script, string expected)
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "outside.py"), "x", Token);
        var run = new Run(_root, Zip(("a.py", "x"), ("b/c.py", "x"))) { Script = script };
        await FluentActions.Awaiting(() => Module().RunAsync(run, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage(expected);
        run.Started.Should().BeEmpty();
    }

    /// <summary>It is all that a command shows of a failed job, and what an agent goes by to put its script right.</summary>
    [Fact]
    public async Task AFailedScriptSaysWhatWentWrongAndWhere()
    {
        var run = new Run(_root, Zip(("a.py", "x")));
        run.Lines = ["Traceback (most recent call last):", "  File \"/work/a.py\", line 3, in <module>", "    run()", "  File \"/work/kit.py\", line 12, in run", "    pot()", "NameError: name 'pot' is not defined"];
        run.Blender = _ => 1;
        await FluentActions.Awaiting(() => Module().RunAsync(run, Token)).Should().ThrowAsync<ModuleFailedException>()
            .WithMessage("The script failed: NameError: name 'pot' is not defined (kit.py, line 12)");
        run.Said.Should().Contain("    pot()", "the rest is in the job's output");

        run = new Run(_root, Zip(("a.py", "x"))) { Blender = _ => 0 };
        await FluentActions.Awaiting(() => Module().RunAsync(run, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("The script finished, but made no files.*");
    }

    /// <summary>Matt's own scripts ask for OPTIX, and Blender on a Mac refuses the word.</summary>
    [Fact]
    public async Task AScriptForAnNvidiaCardUsesTheMacsGraphicsAndItsCopyIsNotAResult()
    {
        string text = "";
        var run = new Run(_root, Zip(("a.py", "prefs.compute_device_type = 'OPTIX'\nd.use = d.type == \"CUDA\"  # not OPTIX here\n"))) { Preview = "no" };
        run.Blender = start =>
        {
            text = File.ReadAllText(Path.Combine(start.WorkingFolder!, "a.py"));
            File.WriteAllText(Path.Combine(start.WorkingFolder!, "a.png"), "x");
            return 0;
        };
        await new BlenderModule("blender", "METAL").RunAsync(run, Token);
        text.Should().Be("prefs.compute_device_type = 'METAL'\nd.use = d.type == \"METAL\"  # not OPTIX here\n");
        run.Kept.Should().Equal("a.png");
    }

    [Fact]
    public async Task APreviewThatFailsDoesntSpoilTheJob()
    {
        var run = new Run(_root, Zip(("a.py", "x"))) { PreviewWorks = false };
        run.Blender = start =>
        {
            File.WriteAllText(Path.Combine(start.WorkingFolder!, "a.glb"), "x");
            return 0;
        };
        await Module().RunAsync(run, Token);
        run.Kept.Should().Equal("a.glb");
        run.Said.Should().Contain("There is no preview: Blender couldn't make one.");
    }

    /// <summary>An add-on's zip may hold it in a folder of its own; a pack of files is as it is, over what is there.</summary>
    [Fact]
    public void AnAddOnIsUnpackedWhereBlenderLooksForIt()
    {
        string folder = Path.Combine(_root, "extensions", "thing");
        BlenderFiles.Unpack(Zip(("thing-1.0/blender_manifest.toml", "x"), ("thing-1.0/lib/a.py", "x")), folder);
        BlenderFiles.Unpack(Zip(("clothes/hat.mhclo", "x")), folder);
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .Should().BeEquivalentTo("blender_manifest.toml", "lib/a.py", "clothes/hat.mhclo");
    }

    [Fact]
    public async Task ItIsDownloadedOnceAndADifferentFileIsRefused()
    {
        byte[] zip = await File.ReadAllBytesAsync(Zip(("blender_manifest.toml", "x")), Token);
        (HttpListener listener, int port) = LocalSite.Start();
        using HttpListener site = listener;
        int asked = 0;
        Task serving = Task.Run(async () =>
        {
            while (asked < 2)
            {
                HttpListenerContext call = await site.GetContextAsync();
                asked++;
                await call.Response.OutputStream.WriteAsync(zip);
                call.Response.Close();
            }
        }, Token);
        var run = new Run(_root, "");
        string url = $"http://127.0.0.1:{port}/thing.zip", right = Convert.ToHexStringLower(SHA256.HashData(zip));
        var thing = new BlenderFiles("thing-1.0", url, right, zip.Length, "extensions/thing", "Download a thing");
        (await thing.IsMetAsync(run, Token)).Should().BeFalse();
        await thing.EnsureAsync(run, Token);
        (await thing.IsMetAsync(run, Token)).Should().BeTrue();
        File.Exists(Path.Combine(BlenderFiles.Home(run), "extensions", "thing", "blender_manifest.toml")).Should().BeTrue();

        var other = new BlenderFiles("other-1.0", url, new string('a', 64), zip.Length, "extensions/other", "Download another");
        await FluentActions.Awaiting(() => other.EnsureAsync(run, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("*has changed*");
        (await other.IsMetAsync(run, Token)).Should().BeFalse();
        await serving;
    }

    [Fact]
    public async Task ARealScriptMakesAModelAndItsPreview()
    {
        Assert.SkipUnless(RealBlender is not null, "Needs Blender: set MODELR_BLENDER to its program.");
        string zip = Zip(("art/kit.py", "import bpy\ndef pot():\n    bpy.ops.mesh.primitive_cylinder_add()\n    return bpy.context.object\n"), ("art/build.py", """
            import pathlib, sys
            sys.path.insert(0, str(pathlib.Path(__file__).parent))
            import bpy, kit
            print("ADDONS", "rigify" in bpy.context.preferences.addons)
            bpy.ops.wm.read_factory_settings(use_empty=True)
            pot = kit.pot()
            paint = pot.data.color_attributes.new("Color", "BYTE_COLOR", "CORNER")
            for c in paint.data: c.color = (.8, .1, .05, 1)
            out = pathlib.Path(sys.argv[sys.argv.index("--") + 1])
            for name in ("chili", "stew"):
                bpy.ops.export_scene.fbx(filepath=str(out / (name + ".fbx")), colors_type="SRGB")
            bpy.ops.wm.save_as_mainfile(filepath=str(pathlib.Path(__file__).parent / "pot.blend"))
            """));
        var run = new Run(_root, zip) { Script = "art/build.py", Args = "{out}" };
        await new BlenderModule(RealBlender!, null).RunAsync(run, Token);
        run.Said.Should().Contain("ADDONS True");
        run.Kept.Should().Equal("barrel-preview.png", "chili.fbx", "stew.fbx", "pot.blend");
        new FileInfo(Path.Combine(run.WorkFolder, "barrel-preview.png")).Length.Should().BeGreaterThan(20_000, "there is something to see in it");

        // The .blend by itself: it has no camera, so only a preview.
        var alone = new Run(_root, Path.Combine(run.WorkFolder, "pot.blend"));
        await new BlenderModule(RealBlender!, null).RunAsync(alone, Token);
        alone.Kept.Should().Equal("barrel-preview.png");
        alone.Said.Should().Contain(line => line.Contains("has no camera"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static BlenderModule Module() => new("blender", null);

    private string Zip(params (string Name, string Text)[] files)
    {
        string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach ((string name, string text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        return path;
    }

    /// <summary>Runs a stand-in, or the real program when there is one and no stand-in is given.</summary>
    private sealed class Run(string root, string files) : IModuleRun
    {
        public string? Script { get; init; }

        public string? Args { get; init; }

        public string Results { get; init; } = "files";

        public string Preview { get; init; } = "yes";

        public Func<ProgramStart, int>? Blender { get; set; }

        public bool PreviewWorks { get; init; } = true;

        public string[] Lines { get; set; } = [];

        public List<ProgramStart> Started { get; } = [];

        public List<string> Said { get; } = [];

        public List<string> Kept { get; } = [];

        public InputValues Values => new(new Dictionary<string, string?> { ["name"] = "barrel", ["results"] = Results, ["preview"] = Preview, ["script"] = Script, ["args"] = Args }
            .Where(v => v.Value is not null).ToDictionary(v => v.Key, v => v.Value!), new Dictionary<string, string> { ["files"] = files });

        public string? Model => null;

        public string ModuleFolder => AppContext.BaseDirectory;

        public string ToolsFolder { get; } = Path.Combine(root, "tools");

        public string? EarlierInstall => null;

        public string WorkFolder { get; } = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;

        public int? Heat => null;

        public string? Secret(string name) => null;

        public void Say(string line) => Said.Add(line);

        public void Progress(int percent)
        {
        }

        public string NewOutput(string name, string extension) => Path.Combine(WorkFolder, $"{name}.{extension}");

        public void Keep(string path)
        {
            File.Exists(path).Should().BeTrue();
            Kept.Add(Path.GetFileName(path));
        }

        public async Task<int> RunProgramAsync(ProgramStart program, CancellationToken cancellationToken, Action<string>? onLine = null)
        {
            Started.Add(program);
            if (Blender is not null)
            {
                foreach (string line in Lines)
                    onLine?.Invoke(line);
                if (!program.Arguments.Any(a => a.EndsWith("preview.py", StringComparison.Ordinal)))
                    return Blender(program);
                if (PreviewWorks)
                    await File.WriteAllTextAsync(program.Arguments.First(a => a.EndsWith("-preview.png", StringComparison.Ordinal)), "x", cancellationToken);
                return PreviewWorks ? 0 : 3;
            }
            var start = new System.Diagnostics.ProcessStartInfo(program.File, program.Arguments) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = program.WorkingFolder };
            foreach ((string name, string? value) in program.Environment)
                start.Environment[name] = value;
            using var real = System.Diagnostics.Process.Start(start)!;
            Task<string> errors = real.StandardError.ReadToEndAsync(cancellationToken);
            foreach (string line in ((await real.StandardOutput.ReadToEndAsync(cancellationToken)) + await errors).ReplaceLineEndings("\n").Split('\n'))
                onLine?.Invoke(line);
            await real.WaitForExitAsync(cancellationToken);
            return real.ExitCode;
        }
    }
}
