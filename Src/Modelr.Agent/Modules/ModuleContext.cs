using Modelr.Agent.Programs;
using Modelr.Agent.Storage;
using Modelr.Core.Modules;

namespace Modelr.Agent.Modules;

/// <summary>What a module gets from the agent.</summary>
internal sealed class ModuleContext(
    string moduleFolder, string toolsFolder, string workFolder, ProgramRunner programs, Action<string> say, Action<int> progress,
    Func<string, string?>? secrets = null, string? earlierInstall = null)
    : IModuleContext
{
    public string ModuleFolder { get; } = moduleFolder;

    public string ToolsFolder { get; } = toolsFolder;

    public string WorkFolder { get; } = workFolder;

    public string? Secret(string name) => secrets?.Invoke(name);

    public string? EarlierInstall { get; } = earlierInstall is not null && Directory.Exists(earlierInstall) ? earlierInstall : null;

    public void Say(string line) => say(line);

    public void Progress(int percent) => progress(Math.Clamp(percent, 0, 100));

    public Task<int> RunProgramAsync(ProgramStart program, CancellationToken cancellationToken, Action<string>? onLine = null) =>
        programs.RunAsync(program, onLine ?? Say, cancellationToken);

    public async Task<IReadOnlyList<IRequirement>> MissingAsync(IModule module, CancellationToken cancellationToken)
    {
        List<IRequirement> missing = [];
        foreach (IRequirement requirement in module.Requirements)
        {
            if (!await requirement.IsMetAsync(this, cancellationToken).ConfigureAwait(false))
                missing.Add(requirement);
        }
        return missing;
    }
}

/// <summary>What a module gets to run one job.</summary>
internal sealed class ModuleRun(ModuleContext context, InputValues values, AgentFolders folders, Action<string> keep) : IModuleRun
{
    public InputValues Values { get; } = values;

    public int Kept { get; private set; }

    public string ModuleFolder => context.ModuleFolder;

    public string ToolsFolder => context.ToolsFolder;

    public string WorkFolder => context.WorkFolder;

    public string? Secret(string name) => context.Secret(name);

    public string? EarlierInstall => context.EarlierInstall;

    public void Say(string line) => context.Say(line);

    public void Progress(int percent) => context.Progress(percent);

    public Task<int> RunProgramAsync(ProgramStart program, CancellationToken cancellationToken, Action<string>? onLine = null) =>
        context.RunProgramAsync(program, cancellationToken, onLine);

    public string NewOutput(string name, string extension) => folders.NewOutput(name, extension);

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
