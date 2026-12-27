using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Modules;

namespace Modelr.Client;

/// <summary>Whether a module can be used now with one of its models, and what setting it up would do.</summary>
public sealed record Readiness(ModuleView Module, string? Model)
{
    /// <summary>What the model needs as well. An older agent doesn't say: then it counts as set up whenever its module is.</summary>
    public IReadOnlyList<RequirementView> ModelMissing => MissingFor(Module, Model);

    public bool IsReady => Module.State != ModuleState.Unavailable && Module.Missing.Count == 0
        && (Model is null ? Module.State == ModuleState.Ready : ModelMissing.Count == 0);

    public bool NeedsSetup => Module.State != ModuleState.Unavailable && !IsReady;

    /// <summary>What setting it up does, and roughly how much it downloads. Empty when there is nothing to do.</summary>
    public string Plan
    {
        get
        {
            if (Module.State == ModuleState.Unavailable)
                return "It can't be used: " + Module.Problem;
            if (!NeedsSetup)
                return "";
            List<RequirementView> missing = [.. Module.Missing, .. ModelMissing];
            return string.Join("\n", missing.Select(r => "- " + r.Plan)) + $"\n\nAbout {SizeText.Of(missing.Sum(r => r.DownloadBytes))} in all.";
        }
    }

    /// <summary>What can be done with it now, in a few words.</summary>
    public ReportLine Line => new(Module.Id, $"{Module.Description?.Name ?? Module.Id}: " + (Module.State == ModuleState.Unavailable
            ? "can't be used: " + Module.Problem
            : IsReady ? "ready" : "needs setting up, about " + SizeText.Of(Module.Missing.Concat(ModelMissing).Sum(r => r.DownloadBytes))),
        IsReady ? GaugeTone.Normal : Module.State == ModuleState.Unavailable ? GaugeTone.Bad : GaugeTone.Warm);

    public static IReadOnlyList<RequirementView> MissingFor(ModuleView module, string? model) =>
        module.Models.FirstOrDefault(m => m.Id == model)?.Missing ?? [];

    /// <summary>The model to use unless another is asked for: the wanted one, else the first set up, else the first. Null if it has none.</summary>
    public static string? ModelFor(ModuleView module, string? wanted)
    {
        IReadOnlyList<ModelDescription> models = module.Description?.Models ?? [];
        return (models.FirstOrDefault(m => m.Id == wanted) ?? models.FirstOrDefault(m => MissingFor(module, m.Id).Count == 0) ?? models.FirstOrDefault())?.Id;
    }
}
