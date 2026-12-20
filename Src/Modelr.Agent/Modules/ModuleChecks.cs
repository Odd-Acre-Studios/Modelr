using Modelr.Agent.Programs;
using Modelr.Agent.Storage;
using Modelr.Core.Api;
using Modelr.Core.Modules;

namespace Modelr.Agent.Modules;

/// <summary>Finds out whether modules are ready. A check that fails or hangs only affects its own module.</summary>
public sealed class ModuleChecks(AgentFolders folders, ProgramRunner programs, Func<string?> earlierInstall)
{
    private static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(20);

    public async Task<ModuleView> ViewAsync(ModuleEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Module is not { } module)
            return new ModuleView(entry.Id, ModuleState.Unavailable, null, entry.Problem, []);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(CheckLimit);
        var context = new ModuleContext(entry.Folder, folders.Tools, folders.Work, programs, _ => { }, _ => { }, earlierInstall: earlierInstall());
        try
        {
            // Off this thread and with its own limit, for a check that blocks or ignores being canceled.
            (IReadOnlyList<IRequirement> missing, List<ModelView> models) = await Task.Run(async () =>
            {
                IReadOnlyList<IRequirement> shared = await context.MissingAsync(module, limit.Token).ConfigureAwait(false);
                List<ModelView> each = [];
                foreach (ModelDescription model in module.Description.Models)
                {
                    List<IRequirement> own = [];
                    foreach (IRequirement requirement in module.ModelRequirements(model.Id))
                    {
                        if (!await requirement.IsMetAsync(context, limit.Token).ConfigureAwait(false))
                            own.Add(requirement);
                    }
                    each.Add(new ModelView(model.Id, [.. own.Select(r => View(r, context))]));
                }
                return (shared, each);
            }, limit.Token).WaitAsync(CheckLimit, cancellationToken).ConfigureAwait(false);
            // Ready to use: what it shares is in place, and at least one of its models, if it has any.
            bool ready = missing.Count == 0 && (models.Count == 0 || models.Any(m => m.Missing.Count == 0));
            return new ModuleView(entry.Id, ready ? ModuleState.Ready : ModuleState.NeedsSetup, module.Description,
                null, [.. missing.Select(r => View(r, context))]) { Models = models };
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new ModuleView(entry.Id, ModuleState.Unavailable, module.Description, "its check failed: " + exception.Message, []);
        }
    }

    private static RequirementView View(IRequirement requirement, ModuleContext context) =>
        new(requirement.Id, requirement.Describe(context), requirement.DownloadBytes);
}
