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
            IReadOnlyList<IRequirement> missing = await Task.Run(() => context.MissingAsync(module, limit.Token), limit.Token)
                .WaitAsync(CheckLimit, cancellationToken).ConfigureAwait(false);
            return new ModuleView(entry.Id, missing.Count == 0 ? ModuleState.Ready : ModuleState.NeedsSetup, module.Description,
                null, [.. missing.Select(r => new RequirementView(r.Id, r.Describe(context), r.DownloadBytes))]);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new ModuleView(entry.Id, ModuleState.Unavailable, module.Description, "its check failed: " + exception.Message, []);
        }
    }
}
