using System.IO.Compression;
using Modelr.Core.Modules;

namespace Modelr.Modules.Fake;

/// <summary>Does whatever a test asks, well or badly, through a real program.</summary>
public sealed class FakeModule : IModule
{
    public ModuleDescription Description { get; } = new("fake", "Fake",
    [
        new("prompt", "What you want", InputType.Text) { Required = true },
        new("name", "File name", InputType.Name) { Required = true, NameFrom = "picture", NameSuffix = "-fake" },
        new("do", "What to do", InputType.Choice)
        {
            Choices = ["write", "model", "progress", "chatty", "picture", "fail", "throw", "nothing", "empty", "outside", "link", "sleep", "parent-wait", "parent-leave", "read", "stubborn", "list"],
            Default = "write",
        },
        new("picture", "Picture", InputType.File) { Accepts = ["png"] },
        new("count", "How many", InputType.Integer) { Default = "1", Min = 1, Max = 5 },
        new("folder", "Folder", InputType.File) { Accepts = ["zip"], Folders = true },
    ])
    {
        Makes = ["txt", "png"],
        NeedsMemory = true,
        Models =
        [
            new("quick", "Quick fake") { About = "Ready at once.", Facts = [new("Size", "none")] },
            new("detailed", "Detailed fake") { About = "Has to be set up first.", Facts = [new("Size", "1 KB")] },
        ],
    };

    public IReadOnlyList<IRequirement> ModelRequirements(string model) => model == "detailed" ? [new Marker("detailed-model-1.0")] : [];

    /// <summary>A real 1 by 1 picture.</summary>
    public static readonly byte[] Picture = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    public IReadOnlyList<IRequirement> Requirements { get; } = [];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        string name = run.Values.Text("name");
        switch (run.Values.Text("do"))
        {
            case "model":
                string chosen = run.NewOutput(name, "txt");
                await File.WriteAllTextAsync(chosen, run.Model, cancellationToken);
                run.Keep(chosen);
                return;
            case "picture":
                string picture = run.NewOutput(name, "png");
                await File.WriteAllBytesAsync(picture, Picture, cancellationToken);
                run.Keep(picture);
                return;
            case "list": // what is in the folder that was sent
                string list = run.NewOutput(name, "txt");
                using (ZipArchive zip = ZipFile.OpenRead(run.Values.FilePath("folder")!))
                    await File.WriteAllLinesAsync(list, zip.Entries.Select(e => e.FullName), cancellationToken);
                run.Keep(list);
                return;
            case "fail":
                int exit = await ToolAsync(run, cancellationToken, "fail");
                throw new ModuleFailedException($"The fake tool failed ({exit}).");
            case "throw":
                throw new InvalidOperationException("a mistake in the module");
            case "nothing":
                return;
            case "empty":
                string empty = run.NewOutput(name, "txt");
                await File.WriteAllTextAsync(empty, "", cancellationToken);
                run.Keep(empty);
                return;
            case "outside":
                string outside = Path.Combine(run.WorkFolder, "..", "outside.txt");
                await File.WriteAllTextAsync(outside, "x", cancellationToken);
                run.Keep(outside);
                return;
            case "link":
                // The test has put a link called "way-out" in the output folder.
                string linked = Path.Combine(Path.GetDirectoryName(run.NewOutput(name, "txt"))!, "way-out", "x.txt");
                await File.WriteAllTextAsync(linked, "x", cancellationToken);
                run.Keep(linked);
                return;
            case "chatty":
                // As a busy tool does: a great deal of output, and its progress with it.
                for (int i = 1; i <= 3000; i++)
                {
                    run.Say($"working {i}");
                    if (i % 30 == 0)
                        run.Progress(i / 30);
                }
                await ToolAsync(run, cancellationToken, "sleep", "120");
                return;
            case "progress":
                run.Progress(30);
                await ToolAsync(run, cancellationToken, "sleep", "120");
                return;
            case "sleep":
                await ToolAsync(run, cancellationToken, "sleep", "120");
                return;
            case "parent-wait":
                await ToolAsync(run, cancellationToken, "parent", "wait");
                return;
            case "parent-leave":
                await ToolAsync(run, cancellationToken, "parent", "leave");
                break;
            case "read":
                await ToolAsync(run, cancellationToken, "read");
                break;
            case "stubborn":
                // Ignores being canceled, then hands in a result long after its job is over.
                await Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None);
                string late = run.NewOutput(name, "txt");
                await File.WriteAllTextAsync(late, "late", CancellationToken.None);
                run.Say("too late");
                run.Keep(late);
                return;
        }
        long count = run.Values.Integer("count");
        for (int i = 1; i <= count; i++)
        {
            string path = run.NewOutput(name, "txt");
            await ToolAsync(run, cancellationToken, "write", path, run.Values.Text("prompt"));
            run.Keep(path);
            run.Progress((int)(100 * i / count));
        }
    }

    private static Task<int> ToolAsync(IModuleRun run, CancellationToken cancellationToken, params string[] args) =>
        run.RunProgramAsync(new ProgramStart("dotnet", [Path.Combine(run.ModuleFolder, "Modelr.FakeTool.dll"), .. args]), cancellationToken);
}

/// <summary>Goes on until it is told to end, by a file named after it with ".end" in the tools folder.</summary>
public abstract class WaitingModule(string id, Sharing sharing) : IModule
{
    public ModuleDescription Description { get; } = new(id, "Fake " + id, [new("prompt", "What you want", InputType.Text) { Required = true }])
    {
        Makes = ["txt"],
        Sharing = sharing,
        BesideNeedsBytes = 20_000_000_000,
    };

    public IReadOnlyList<IRequirement> Requirements { get; } = [];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        string name = run.Values.Text("prompt"), last = "";
        while (!File.Exists(Path.Combine(run.ToolsFolder, name + ".end")))
        {
            string now = $"neighbor {(run.NeighborProcessors is null ? "no" : "yes")}, ahead {(run.AheadProcessors is null ? "no" : "yes")}";
            if (now != last)
                run.Say(last = now);
            run.Did(0.01);
            await Task.Delay(10, cancellationToken);
        }
        string path = run.NewOutput(name, "txt");
        await File.WriteAllTextAsync(path, name, cancellationToken);
        run.Keep(path);
    }
}

public sealed class LongModule() : WaitingModule("long", Sharing.MakesRoom);

public sealed class ShortModule() : WaitingModule("short", Sharing.Beside);

/// <summary>Has to be set up before it works.</summary>
public sealed class NeedyModule : IModule
{
    public ModuleDescription Description { get; } = new("needy", "Needs setting up", []);

    public IReadOnlyList<IRequirement> Requirements { get; } = [new Marker("first-1.0"), new Marker("second-2.0")];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        string path = run.NewOutput("needy", "txt");
        await File.WriteAllTextAsync(path, "ready", cancellationToken);
        run.Keep(path);
    }

}

/// <summary>A file in the tools folder, standing for something that has to be installed.</summary>
internal sealed class Marker(string id) : IRequirement
{
    public string Id => id;

    public string Plan => "Put " + id + " in place";

    public long DownloadBytes => 1000;

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) =>
        Task.FromResult(File.Exists(Path.Combine(context.ToolsFolder, id)));

    public Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(Path.Combine(context.ToolsFolder, id), id, cancellationToken);
}

/// <summary>Can't even be created.</summary>
public sealed class BrokenModule : IModule
{
    public BrokenModule() => throw new InvalidOperationException("it is broken on purpose");

    public ModuleDescription Description => throw new NotSupportedException();

    public IReadOnlyList<IRequirement> Requirements => [];

    public Task RunAsync(IModuleRun run, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Loads, but its check fails.</summary>
public sealed class UncheckableModule : IModule
{
    public ModuleDescription Description { get; } = new("uncheckable", "Can't be checked", []);

    public IReadOnlyList<IRequirement> Requirements => throw new InvalidOperationException("the check broke on purpose");

    public Task RunAsync(IModuleRun run, CancellationToken cancellationToken) => Task.CompletedTask;
}
