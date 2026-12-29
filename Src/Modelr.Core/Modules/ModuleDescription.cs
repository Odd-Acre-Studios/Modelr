using System.Text.RegularExpressions;

namespace Modelr.Core.Modules;

/// <summary>What a module is, for the agent to check jobs against and the app to build its form from.</summary>
public sealed record ModuleDescription(string Id, string Name, IReadOnlyList<InputDescription> Inputs)
{
    /// <summary>File types it makes, without the dot.</summary>
    public IReadOnlyList<string> Makes { get; init; } = [];

    /// <summary>Whether Ollama's models must be unloaded first to make room.</summary>
    public bool NeedsMemory { get; init; }

    /// <summary>Whether another job may run at the same time.</summary>
    public Sharing Sharing { get; init; }

    /// <summary>
    /// Unless it is <see cref="Sharing.Alone"/>: how much memory has to be free before it starts next to another job. With the Mac to
    /// itself it starts anyway.
    /// </summary>
    public long BesideNeedsBytes { get; init; }

    /// <summary>
    /// The AI models it can use. The first is the one it uses unless another is chosen. Empty for a module that uses none.
    /// Adding one later is only a new entry here, with what it needs in <see cref="IModule.ModelRequirements"/>.
    /// </summary>
    public IReadOnlyList<ModelDescription> Models { get; init; } = [];
}

/// <summary>How a module's jobs get along with others.</summary>
public enum Sharing
{
    /// <summary>Has the Mac to itself.</summary>
    Alone,

    /// <summary>
    /// Goes on for long, and does less while others need processors: <see cref="IModuleContext.NeighborProcessors"/> and
    /// <see cref="IModuleContext.AheadProcessors"/>. Two of these can run at once, with one <see cref="Beside"/>.
    /// </summary>
    MakesRoom,

    /// <summary>May run next to those that make room, one at a time: short, and not after the same thing.</summary>
    Beside,
}

/// <summary>An AI model a module can use, described for choosing between them.</summary>
public sealed record ModelDescription(string Id, string Name)
{
    /// <summary>What it is, and what it is good at, in a sentence or two.</summary>
    public string? About { get; init; }

    /// <summary>Facts to show beside it, such as its size, what it makes and its license.</summary>
    public IReadOnlyList<ModelFact> Facts { get; init; } = [];
}

public sealed record ModelFact(string Name, string Value);

public enum InputType
{
    Text,

    /// <summary>Letters, digits, <c>-</c> and <c>_</c>: safe in a file name.</summary>
    Name,
    Integer,
    Number,
    Choice,

    /// <summary>The id of an earlier result or a file sent from the PC; never a path.</summary>
    File,
}

public sealed record InputDescription(string Id, string Label, InputType Type)
{
    public bool Required { get; init; }

    public string? Default { get; init; }

    public double? Min { get; init; }

    public double? Max { get; init; }

    /// <summary>The options of a <see cref="InputType.Choice"/>.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>The file types a <see cref="InputType.File"/> takes, without the dot.</summary>
    public IReadOnlyList<string> Accepts { get; init; } = [];

    /// <summary>
    /// For a <see cref="InputType.File"/> that takes a zip: a folder, or several files and folders, can be given too. They are
    /// zipped on the PC on the way, keeping where each was.
    /// </summary>
    public bool Folders { get; init; }

    /// <summary>
    /// For a <see cref="InputType.Name"/>: the file input whose file's name it starts from, when one is chosen. Otherwise it
    /// starts from the prompt. Either way it is only a suggestion, used if no name is typed.
    /// </summary>
    public string? NameFrom { get; init; }

    /// <summary>For a <see cref="InputType.Name"/>: added to a name taken from a file, such as "-game".</summary>
    public string? NameSuffix { get; init; }
}

/// <summary>Catches a description that couldn't work before anyone meets it as a broken form.</summary>
public static partial class ModuleRules
{
    public static IReadOnlyList<string> Problems(ModuleDescription description)
    {
        List<string> problems = [];
        if (!Id().IsMatch(description.Id))
            problems.Add("its id must be lowercase letters, digits and dashes");
        if (string.IsNullOrWhiteSpace(description.Name))
            problems.Add("it has no name");
        foreach (IGrouping<string, InputDescription> same in description.Inputs.GroupBy(i => i.Id).Where(g => g.Count() > 1))
            problems.Add($"two inputs are called '{same.Key}'");
        foreach (InputDescription input in description.Inputs)
        {
            if (!Id().IsMatch(input.Id))
                problems.Add($"the input id '{input.Id}' must be lowercase letters, digits and dashes");
            if (input.Type == InputType.Choice && input.Choices.Count == 0)
                problems.Add($"'{input.Id}' has no choices");
            if (input.Type == InputType.File && input.Accepts.Count == 0)
                problems.Add($"'{input.Id}' doesn't say which files it takes");
            if (input.NameFrom is { } from && description.Inputs.All(i => i.Id != from || i.Type != InputType.File))
                problems.Add($"'{input.Id}' takes its name from '{from}', which isn't a file input");
            if (input.Default is { } value && ValueRules.Problem(input, value) is { } problem)
                problems.Add($"the default of '{input.Id}' isn't allowed: {problem}");
        }
        foreach (IGrouping<string, ModelDescription> same in description.Models.GroupBy(m => m.Id).Where(g => g.Count() > 1))
            problems.Add($"two models are called '{same.Key}'");
        foreach (ModelDescription model in description.Models)
        {
            if (!Id().IsMatch(model.Id))
                problems.Add($"the model id '{model.Id}' must be lowercase letters, digits and dashes");
            if (string.IsNullOrWhiteSpace(model.Name))
                problems.Add($"the model '{model.Id}' has no name");
        }
        return problems;
    }

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,39}\z")]
    private static partial Regex Id();
}
