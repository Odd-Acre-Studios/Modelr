using System.Globalization;
using Modelr.Core.Modules;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Modelr.Cli;

/// <summary>What a module takes, from its own description: the same words as the app's form.</summary>
internal static class ModuleHelp
{
    public static IRenderable Draw(ModuleDescription module, string? model, string folder)
    {
        var options = new Grid().AddColumn(new GridColumn().NoWrap().PadLeft(4).PadRight(2)).AddColumn(new GridColumn().PadRight(0));
        foreach (InputDescription input in module.Inputs)
            options.AddRow(new Text($"--{input.Id} <{Kind(input)}>"), new Text(About(input)));
        options.AddRow(new Text($"--{MakeOptions.Times} <NUMBER>"), new Text("How many times to make it. Usually 1"));
        if (module.Models.Count > 0)
            options.AddRow(new Text($"--{MakeOptions.AiModel} <NAME>"), new Text("One of the AI models below. Now " + model));
        options.AddRow(new Text($"--{MakeOptions.SaveTo} <FOLDER>"), new Text("Where on this PC. " + (folder.Length > 0 ? "Usually " + folder : "No folder is chosen yet")));
        options.AddRow(new Text($"--{MakeOptions.NoWait}"), new Text("Only queue it"));
        List<IRenderable> all = [new Text($"{module.Name}. Makes: {string.Join(", ", module.Makes)}\n"), new Text("OPTIONS:"), options];
        if (module.Models.Count > 0)
        {
            var models = new Grid().AddColumn(new GridColumn().NoWrap().PadLeft(4).PadRight(2)).AddColumn(new GridColumn().PadRight(0));
            foreach (ModelDescription one in module.Models)
                models.AddRow(new Text(one.Id), new Text($"{one.Name}. {one.About}"));
            all.AddRange([new Text("\nAI MODELS:"), models]);
        }
        return new Rows(all);
    }

    private static string Kind(InputDescription input) => input.Type switch
    {
        InputType.Integer or InputType.Number => "NUMBER",
        InputType.Name => "NAME",
        InputType.File => "FILE",
        InputType.Choice => "CHOICE",
        _ => "TEXT",
    };

    private static string About(InputDescription input)
    {
        List<string> facts = [];
        if (input.Type == InputType.Choice)
            facts.Add("One of: " + string.Join(", ", input.Choices));
        if (input.Type == InputType.File)
            facts.Add($"A {string.Join(", ", input.Accepts)} file here, or the name of one on the Mac"
                + (input.Folders ? ". Or a folder: give it again for more files and folders" : ""));
        if (input is { Min: { } min, Max: { } max })
            facts.Add(string.Create(CultureInfo.InvariantCulture, $"From {min} to {max}"));
        if (input.Default is { } usual)
            facts.Add("Usually " + usual);
        else if (input.Type == InputType.Name)
            facts.Add("Left out, one is made up");
        else if (input.Required)
            facts.Add("Needed");
        return input.Label + (facts.Count > 0 ? ". " + string.Join(". ", facts) : "");
    }
}
