using Modelr.Agent.Modules;
using Modelr.Core.Api;
using Modelr.Core.Modules;
using Modelr.Core.Tests;

namespace Modelr.Agent.Tests;

/// <summary>Each module has a page in Docs that says everything it takes. The rest of Docs is checked in Modelr.Core.Tests.</summary>
public sealed class ModuleDocsTests
{
    [Fact]
    public async Task EveryModulesPageHasItsInputsRangesChoicesAndModels()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        List<string> missing = [];
        int checkedModules = 0;
        foreach (ModuleEntry entry in agent.Host.Modules.Entries.Where(e => e.Module?.GetType().Assembly.GetName().Name is { } name && !name.EndsWith(".Fake", StringComparison.Ordinal)))
        {
            checkedModules++;
            string path = RepositoryPaths.Resolve($"Docs/modules/{entry.Id}.md");
            string page = File.Exists(path) ? await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken) : "";
            ModuleDescription module = entry.Module!.Description;
            foreach (InputDescription input in module.Inputs)
            {
                string row = page.Split('\n').FirstOrDefault(line => line.StartsWith($"| `--{input.Id}` |", StringComparison.Ordinal)) ?? "";
                IEnumerable<string> facts = input.Type switch
                {
                    InputType.Choice => [.. input.Choices, input.Default!],
                    InputType.Integer or InputType.Number => [Number(input.Min), Number(input.Max), input.Default!],
                    InputType.File => input.Accepts,
                    _ => [],
                };
                missing.AddRange(facts.Prepend("|").Where(fact => !row.Contains(fact, StringComparison.Ordinal)).Select(fact => $"{entry.Id}: --{input.Id}: {fact}"));
            }
            missing.AddRange(module.Models.Where(m => !page.Contains($"| `{m.Id}` |", StringComparison.Ordinal)).Select(m => $"{entry.Id}: {m.Id}"));
        }
        checkedModules.Should().BeGreaterThan(5, "or it looked at nothing");
        missing.Should().BeEmpty("Docs/modules/<id>.md has a row for each input and AI model, with what it accepts");
    }

    private static string Number(double? value) => value?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "";
}
