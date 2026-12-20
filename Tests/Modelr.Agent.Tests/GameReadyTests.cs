using System.Diagnostics;

namespace Modelr.Agent.Tests;

/// <summary>
/// The Game-ready script for real, in Blender: wherever MODELR_BLENDER names a Blender program, since none is installed on
/// CI. It makes its own small model to work on.
/// </summary>
public sealed class GameReadyTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private static string? Blender => Environment.GetEnvironmentVariable("MODELR_BLENDER") is { Length: > 0 } path && File.Exists(path) ? path : null;

    /// <summary>A model is saved as the same type it came as (Matt, 2026-12-20), lighter, with its textures inside.</summary>
    [Theory]
    [InlineData("glb")]
    [InlineData("fbx")]
    public async Task AModelComesBackAsTheSameTypeItWasGiven(string type)
    {
        Assert.SkipUnless(Blender is not null, "Needs Blender: set MODELR_BLENDER to its program.");
        string model = Path.Combine(_folder, "ball." + type), light = Path.Combine(_folder, "ball-game." + type);
        await BlenderAsync(Script("make.py", $$"""
            import bpy, sys
            bpy.ops.wm.read_factory_settings(use_empty=True)
            bpy.ops.mesh.primitive_uv_sphere_add(segments=64, ring_count=32)
            mat = bpy.data.materials.new("Paint")
            mat.use_nodes = True
            mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.8, 0.3, 0.1, 1)
            bpy.context.object.data.materials.append(mat)
            out = sys.argv[-1]
            if out.endswith(".fbx"):
                bpy.ops.export_scene.fbx(filepath=out)
            else:
                bpy.ops.export_scene.gltf(filepath=out, export_format="GLB")
            """), model);

        string script = Path.Combine(AppContext.BaseDirectory, "Modelr.Modules.GameReady.py");
        // Tried a second time if Blender crashes, as the module does.
        if (Modelr.Modules.GameReady.GameReadyModule.Crashed(await BlenderAsync(script, false, model, light, "500", "256", "0")))
            await BlenderAsync(script, model, light, "500", "256", "0");

        string found = await BlenderAsync(Script("check.py", """
            import bpy, sys
            f = sys.argv[-1]
            bpy.ops.wm.read_factory_settings(use_empty=True)
            (bpy.ops.import_scene.fbx if f.endswith(".fbx") else bpy.ops.import_scene.gltf)(filepath=f)
            o = [o for o in bpy.context.scene.objects if o.type == "MESH"][0]
            print("CHECK", sum(len(p.vertices) - 2 for p in o.data.polygons), len([i for i in bpy.data.images if i.packed_file]))
            """), light);
        string[] check = found.Split('\n').Single(l => l.StartsWith("CHECK", StringComparison.Ordinal)).Split(' ');
        int.Parse(check[1], System.Globalization.CultureInfo.InvariantCulture).Should().BeLessThanOrEqualTo(600, "it was made lighter");
        int.Parse(check[2], System.Globalization.CultureInfo.InvariantCulture).Should().BeGreaterThanOrEqualTo(3, "its baked textures are inside it");
    }

    /// <summary>Only Blender stopping is tried again: the script saying it can't (1) would only say so again.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(139, true)]
    [InlineData(-1073741819, true)]
    public void OnlyACrashIsTriedAgain(int exit, bool crashed) =>
        Modelr.Modules.GameReady.GameReadyModule.Crashed(exit).Should().Be(crashed);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Script(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static async Task<string> BlenderAsync(string script, params string[] arguments) => (await RunAsync(script, true, arguments)).Output;

    private static async Task<int> BlenderAsync(string script, bool mustWork, params string[] arguments) =>
        (await RunAsync(script, mustWork, arguments)).Exit;

    private static async Task<(string Output, int Exit)> RunAsync(string script, bool mustWork, string[] arguments)
    {
        var start = new ProcessStartInfo(Blender!) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in (string[])["-b", "--factory-startup", "--python-exit-code", "1", "--python", script, "--", .. arguments])
            start.ArgumentList.Add(argument);
        using Process blender = Process.Start(start)!;
        Task<string> error = blender.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        string output = await blender.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await blender.WaitForExitAsync(TestContext.Current.CancellationToken);
        if (mustWork)
            blender.ExitCode.Should().Be(0, output + await error);
        return (output, blender.ExitCode);
    }
}
