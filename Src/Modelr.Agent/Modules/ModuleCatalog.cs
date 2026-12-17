using System.Reflection;
using System.Runtime.Loader;
using Modelr.Core.Diagnostics;
using Modelr.Core.Modules;

namespace Modelr.Agent.Modules;

/// <summary>A module that was found, or the reason it can't be used.</summary>
public sealed record ModuleEntry(string Id, IModule? Module, string? Problem)
{
    /// <summary>The module's own files.</summary>
    public string Folder { get; init; } = "";
}

/// <summary>
/// The modules, found by name: every <c>Modelr.Modules.*.dll</c> in the agent's folder. Each is loaded and created on
/// its own, so one that fails is listed with its reason and the rest still work.
/// </summary>
public sealed class ModuleCatalog
{
    private ModuleCatalog(IReadOnlyList<ModuleEntry> entries) => Entries = entries;

    public IReadOnlyList<ModuleEntry> Entries { get; }

    public ModuleEntry? Find(string id) => Entries.FirstOrDefault(e => e.Id == id);

    public static ModuleCatalog Load(IEnumerable<string> folders, DiagLog log)
    {
        List<ModuleEntry> entries = [];
        IEnumerable<string> files = folders.Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "Modelr.Modules.*.dll"))
            .DistinctBy(Path.GetFileName).OrderBy(Path.GetFileName, StringComparer.Ordinal);
        foreach (ModuleEntry found in files.SelectMany(LoadFile))
        {
            ModuleEntry entry = entries.Any(e => e.Id == found.Id)
                ? found with { Id = found.Id + "-duplicate", Module = null, Problem = $"another module is called '{found.Id}' too" }
                : found;
            entries.Add(entry);
            if (entry.Problem is null)
                log.ModuleFound(entry.Id);
            else
                log.ModuleUnavailable(entry.Id, entry.Problem);
        }
        return new ModuleCatalog(entries);
    }

    private static IEnumerable<ModuleEntry> LoadFile(string file)
    {
        Type[] types;
        try
        {
            types = AssemblyLoadContext.Default.LoadFromAssemblyPath(file).GetExportedTypes();
        }
        catch (Exception exception)
        {
            return [new ModuleEntry(Path.GetFileNameWithoutExtension(file), null, "it couldn't be loaded: " + exception.Message)];
        }
        return types.Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IModule)))
            .Select(type => Create(type) with { Folder = Path.GetDirectoryName(file)! });
    }

    private static ModuleEntry Create(Type type)
    {
        try
        {
            var module = (IModule)Activator.CreateInstance(type)!;
            IReadOnlyList<string> problems = ModuleRules.Problems(module.Description);
            return problems.Count == 0
                ? new ModuleEntry(module.Description.Id, module, null)
                : new ModuleEntry(type.Name, null, string.Join("; ", problems));
        }
        catch (Exception exception)
        {
            // Whatever a module throws is its own problem, never the agent's.
            Exception cause = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            return new ModuleEntry(type.Name, null, "it couldn't be started: " + cause.Message);
        }
    }
}
