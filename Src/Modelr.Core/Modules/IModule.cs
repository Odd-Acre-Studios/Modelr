namespace Modelr.Core.Modules;

/// <summary>
/// One thing the Mac can do, such as making a picture. A module is complete in its own project and uses nothing but
/// Modelr.Core, so adding, changing or breaking one can't affect another. It needs a public constructor without
/// parameters: the agent finds and creates it by itself.
/// </summary>
public interface IModule
{
    ModuleDescription Description { get; }

    /// <summary>What has to be on the Mac first, in the order to set it up, whichever model is used.</summary>
    IReadOnlyList<IRequirement> Requirements { get; }

    /// <summary>What one of its models needs as well, by the model's id: only set up when that model is chosen.</summary>
    IReadOnlyList<IRequirement> ModelRequirements(string model) => [];

    /// <summary>
    /// Does one job. Returning means success; throw <see cref="ModuleFailedException"/> to say what went wrong.
    /// </summary>
    Task RunAsync(IModuleRun run, CancellationToken cancellationToken);
}

/// <summary>
/// Something a module needs: a program, source code or an AI model, pinned to an exact version. Setting it up must be
/// safe to repeat, so installing and repairing are the same thing.
/// </summary>
public interface IRequirement
{
    /// <summary>Names it and its version, so modules that share one share the same copy.</summary>
    string Id { get; }

    /// <summary>What setting it up does, shown before you agree to it.</summary>
    string Plan { get; }

    long DownloadBytes { get; }

    /// <summary>What setting it up would do here: it can differ, such as updating a copy already on the Mac.</summary>
    string Describe(IModuleContext context) => Plan;

    Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken);

    Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken);
}

/// <summary>What the agent does for a module, so no module has to do it itself.</summary>
public interface IModuleContext
{
    /// <summary>The module's own files.</summary>
    string ModuleFolder { get; }

    /// <summary>Where requirements are installed, shared by all modules.</summary>
    string ToolsFolder { get; }

    /// <summary>
    /// Where tools were installed before Modelr, by the script it replaces, or null if there is no such folder. What is
    /// there and matches is used as it is, rather than installed again.
    /// </summary>
    string? EarlierInstall { get; }

    /// <summary>An empty folder for this job, deleted afterwards.</summary>
    string WorkFolder { get; }

    /// <summary>
    /// A secret saved on the Mac, such as a Hugging Face token, or null. Only for where it is needed: never show it, log
    /// it or put it on a command line.
    /// </summary>
    string? Secret(string name);

    /// <summary>
    /// How warm the Mac is right now, from 0 (fine) up, or null where that isn't known. The agent stops a job when it gets
    /// too hot. One that can do less at a time can use this to never get there.
    /// </summary>
    int? Heat => null;

    /// <summary>
    /// How many processors a short job beside this one is using, for one that <see cref="Sharing.MakesRoom"/>; null while there
    /// is none.
    /// </summary>
    double? NeighborProcessors => null;

    /// <summary>
    /// How many processors an earlier job is using that makes room too; null while there is none. That one goes first, and this
    /// one takes only what it leaves: sharing evenly would finish the earlier one later, and this one no sooner.
    /// </summary>
    double? AheadProcessors => null;

    /// <summary>
    /// Tells how much more is done, in whatever the module counts. The agent works out from it what sharing the Mac costs. Only
    /// while it goes at full speed: nothing is timed before the first of these, or after the last.
    /// </summary>
    void Did(double amount)
    {
    }

    /// <summary>Shows a line in the job's live output.</summary>
    void Say(string line);

    void Progress(int percent);

    /// <summary>
    /// Runs a program and returns its exit code. Its output goes to the job's live output, or to
    /// <paramref name="onLine"/>. Canceling the job stops it and everything it started.
    /// </summary>
    Task<int> RunProgramAsync(ProgramStart program, CancellationToken cancellationToken, Action<string>? onLine = null);
}

/// <summary>A job being run.</summary>
public interface IModuleRun : IModuleContext
{
    InputValues Values { get; }

    /// <summary>The id of the model chosen for this job, from the module's own list; null if it lists none.</summary>
    string? Model { get; }

    /// <summary>A path in the output folder that isn't in use yet: name.png, then name-2.png and so on.</summary>
    string NewOutput(string name, string extension);

    /// <summary>Records a finished file as a result. It must be inside the output folder.</summary>
    void Keep(string path);
}

/// <summary>
/// A program to run. The arguments are a list, one item each, and never become a shell string: prompts can contain
/// quotes, <c>$</c> and anything else.
/// </summary>
public sealed record ProgramStart(string File, IReadOnlyList<string> Arguments)
{
    public string? WorkingFolder { get; init; }

    /// <summary>
    /// For what keeps many processors busy for long: anything else on the Mac goes first, such as the ssh that a new connection
    /// has to start.
    /// </summary>
    public bool GivesWay { get; init; }

    /// <summary>Changes to the environment; null removes a variable.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();
}

/// <summary>A job that didn't work, with a message fit to show.</summary>
public sealed class ModuleFailedException(string message) : Exception(message);
