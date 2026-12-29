using System.ComponentModel;
using Modelr.Client;
using Modelr.Core.Api;
using Modelr.Core.Modules;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Modelr.Cli.Commands;

/// <summary>What was typed after the module's name, kept whole: see <see cref="MakeOptions"/>.</summary>
internal sealed record Rest(IReadOnlyList<string> Typed);

internal sealed class ModuleOptions : AgentOptions
{
    [CommandArgument(0, "<MODULE>")]
    [Description("Its short name, from: modelr modules")]
    public string Module { get; init; } = "";
}

internal sealed class ModulesCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
{
    protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken)
    {
        List<ModuleView> all = await client.ModulesAsync(cancellationToken);
        Console.Write(Report.Draw([.. all.Select(m => new Readiness(m, Readiness.ModelFor(m, Place.Making.RememberedModel(m.Id))).Line)]));
        return true;
    }
}

internal sealed class MakeCommand(IAnsiConsole console, Surroundings around, Rest rest) : AsyncCommand<ModuleOptions>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ModuleOptions options, CancellationToken cancellationToken)
    {
        Workplace place = around.Place!;
        using AgentConnection connection = await around.ConnectAsync(new AgentOptions { Port = MakeOptions.PortIn(rest.Typed) }, console.WriteLine, cancellationToken);
        ModuleView view = await Modules.FindAsync(connection.Client, options.Module, cancellationToken);
        if (view.Description is not { } module)
        {
            console.WriteLine($"{view.Id} can't be used: {view.Problem}");
            return 1;
        }
        MakeOptions typed = MakeOptions.Read(module, rest.Typed);
        string? model = Modules.Model(view, typed.Chosen(MakeOptions.AiModel), place);
        if (typed.Chosen(MakeOptions.Help) is not null)
        {
            console.Write(ModuleHelp.Draw(module, model, place.Making.RememberedFolder(module.Id) is { Length: > 0 } usual ? usual : place.Keeper.Folder));
            return 0;
        }
        var readiness = new Readiness(view, model);
        if (!readiness.IsReady)
        {
            console.WriteLine(readiness.Plan);
            if (readiness.NeedsSetup)
                console.WriteLine($"It needs setting up first: modelr setup {module.Id}{(model is null ? "" : $" --{MakeOptions.AiModel} {model}")}");
            return 1;
        }

        Dictionary<string, FileChoice> files = [];
        Dictionary<string, string> problems = [];
        foreach (InputDescription input in module.Inputs.Where(i => i.Type == InputType.File && typed.Values.ContainsKey(i.Id)))
        {
            (FileChoice? file, string? problem) = await FileChoice.FindAsync(connection.Client, input, typed.Values[input.Id], cancellationToken);
            if (file is null)
                problems[input.Id] = problem!;
            else
                files[input.Id] = file;
        }
        if (problems.Count > 0)
            return Refuse("Nothing was queued.", problems);

        string? folder = typed.Chosen(MakeOptions.SaveTo);
        MakeOutcome outcome = await place.Making.MakeAsync(connection.Client, new MakeRequest(module)
        {
            Values = typed.Values.Where(v => !files.ContainsKey(v.Key)).ToDictionary(),
            Files = files,
            HowMany = typed.Chosen(MakeOptions.Times) ?? "1",
            // A command starts from the folder it is typed in, as any other does.
            SaveTo = folder is { Length: > 0 } ? Path.GetFullPath(folder) : folder ?? place.Making.RememberedFolder(module.Id),
            Model = model,
            Remember = false,
        }, console.WriteLine, cancellationToken);
        if (outcome.IsProblem)
        {
            Refuse(outcome.Message, outcome.Fields);
            if (outcome.SaveToProblem is { } unusable)
                console.WriteLine($"  --{MakeOptions.SaveTo}: {unusable}");
            if (outcome.Queued.Count == 0)
                return 1;
        }
        else
        {
            console.WriteLine(outcome.Message);
        }
        if (typed.Chosen(MakeOptions.NoWait) is not null)
        {
            console.WriteLine("The app saves what it makes, if it is open. Or later: modelr save");
            return outcome.IsProblem ? 1 : 0;
        }
        return await Follow.RunAsync(console, connection, place, outcome.Queued, cancellationToken) && !outcome.IsProblem ? 0 : 1;
    }

    private int Refuse(string message, IReadOnlyDictionary<string, string> problems)
    {
        console.WriteLine(message);
        foreach ((string input, string problem) in problems)
            console.WriteLine($"  --{input}: {problem}");
        return 1;
    }
}

internal sealed class SetupOptions : AgentOptions
{
    [CommandArgument(0, "<MODULE>")]
    [Description("Its short name, from: modelr modules")]
    public string Module { get; init; } = "";

    [CommandOption("--ai-model <NAME>")]
    [Description("Which of its AI models, if it has several")]
    public string? AiModel { get; init; }
}

internal sealed class SetupCommand(IAnsiConsole console, Surroundings around) : AgentCommand<SetupOptions>(console, around)
{
    protected override async Task<bool> RunAsync(AgentConnection connection, SetupOptions options, CancellationToken cancellationToken)
    {
        ModuleView module = await Modules.FindAsync(connection.Client, options.Module, cancellationToken);
        var readiness = new Readiness(module, Modules.Model(module, options.AiModel, Place));
        if (!readiness.NeedsSetup)
        {
            Console.WriteLine(readiness.IsReady ? "It is already set up." : readiness.Plan);
            return readiness.IsReady;
        }
        Console.WriteLine(readiness.Plan);
        MakeOutcome outcome = await Place.Making.SetUpAsync(connection.Client, module.Id, readiness.Model, cancellationToken);
        if (outcome.IsProblem)
        {
            Console.WriteLine(outcome.Message);
            return false;
        }
        return await Follow.RunAsync(Console, connection, Place, outcome.Queued, cancellationToken);
    }
}

/// <summary>Finding what was typed among what the agent has.</summary>
internal static class Modules
{
    public static async Task<ModuleView> FindAsync(AgentClient client, string typed, CancellationToken cancellationToken)
    {
        List<ModuleView> all = await client.ModulesAsync(cancellationToken);
        return all.FirstOrDefault(m => m.Id.Equals(typed, StringComparison.OrdinalIgnoreCase))
            ?? throw new MistypedException($"There is no module called {typed}. There are: {string.Join(", ", all.Select(m => m.Id))}.");
    }

    public static string? Model(ModuleView module, string? typed, Workplace place)
    {
        IReadOnlyList<ModelDescription> all = module.Description?.Models ?? [];
        if (typed is not null && all.All(m => m.Id != typed))
        {
            throw new MistypedException(all.Count == 0 ? $"{module.Id} uses no AI model."
                : $"{module.Id} has no AI model called {typed}. It has: {string.Join(", ", all.Select(m => m.Id))}.");
        }
        return Readiness.ModelFor(module, typed ?? place.Making.RememberedModel(module.Id));
    }
}
