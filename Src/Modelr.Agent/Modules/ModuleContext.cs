using Modelr.Agent.Jobs;
using Modelr.Agent.Programs;
using Modelr.Agent.Storage;
using Modelr.Core.Modules;

namespace Modelr.Agent.Modules;

/// <summary>What a module gets from the agent.</summary>
internal sealed class ModuleContext(
    string moduleFolder, string toolsFolder, string workFolder, ProgramRunner programs, Action<string> say, Action<int> progress,
    Func<string, string?>? secrets = null, string? earlierInstall = null, Func<int?>? heat = null,
    JobMeter? meter = null, Func<double?>? neighbor = null, Func<double?>? ahead = null, Action<double>? did = null)
    : IModuleContext
{
    public string ModuleFolder { get; } = moduleFolder;

    public string ToolsFolder { get; } = toolsFolder;

    public string WorkFolder { get; } = workFolder;

    public string? Secret(string name) => secrets?.Invoke(name);

    public string? EarlierInstall { get; } = earlierInstall is not null && Directory.Exists(earlierInstall) ? earlierInstall : null;

    public int? Heat => heat?.Invoke();

    public double? NeighborProcessors => neighbor?.Invoke();

    public double? AheadProcessors => ahead?.Invoke();

    public void Did(double amount) => did?.Invoke(amount);

    public void Say(string line) => say(line);

    public void Progress(int percent) => progress(Math.Clamp(percent, 0, 100));

    public async Task<int> RunProgramAsync(ProgramStart program, CancellationToken cancellationToken, Action<string>? onLine = null)
    {
        int? started = null;
        try
        {
            return await programs.RunAsync(program, onLine ?? Say, cancellationToken, id =>
            {
                started = id;
                meter?.Started(id);
            }).ConfigureAwait(false);
        }
        finally
        {
            // Its number can be given to another program later.
            if (started is { } id)
                meter?.Ended(id);
        }
    }

    /// <param name="model">A model of the module's, whose own requirements count too; null for only the shared ones.</param>
    public async Task<IReadOnlyList<IRequirement>> MissingAsync(IModule module, CancellationToken cancellationToken, string? model = null)
    {
        List<IRequirement> missing = [];
        foreach (IRequirement requirement in model is null ? module.Requirements : [.. module.Requirements, .. module.ModelRequirements(model)])
        {
            if (!await requirement.IsMetAsync(this, cancellationToken).ConfigureAwait(false))
                missing.Add(requirement);
        }
        return missing;
    }
}

/// <summary>What a module gets to run one job.</summary>
internal sealed class ModuleRun(ModuleContext context, InputValues values, AgentFolders folders, Action<string> keep, string? model = null)
    : IModuleRun
{
    public InputValues Values { get; } = values;

    public string? Model { get; } = model;

    public int Kept { get; private set; }

    public string ModuleFolder => context.ModuleFolder;

    public string ToolsFolder => context.ToolsFolder;

    public string WorkFolder => context.WorkFolder;

    public string? Secret(string name) => context.Secret(name);

    public string? EarlierInstall => context.EarlierInstall;

    public int? Heat => context.Heat;

    public double? NeighborProcessors => context.NeighborProcessors;

    public double? AheadProcessors => context.AheadProcessors;

    public void Did(double amount) => context.Did(amount);

    public void Say(string line) => context.Say(line);

    public void Progress(int percent) => context.Progress(percent);

    public Task<int> RunProgramAsync(ProgramStart program, CancellationToken cancellationToken, Action<string>? onLine = null) =>
        context.RunProgramAsync(program, cancellationToken, onLine);

    public string NewOutput(string name, string extension) => folders.NewOutput(name, extension, context.WorkFolder);

    public void Keep(string path)
    {
        string real = folders.InsideOutput(path)
            ?? throw new ModuleFailedException("It made a file outside the output folder, so the file wasn't accepted.");
        if (!File.Exists(real) || new FileInfo(real).Length == 0)
            throw new ModuleFailedException("It finished, but its file is missing or empty.");
        keep(real);
        Kept++;
    }
}
