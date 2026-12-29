# Adding a module, an input or an AI model

A module touches only its own folder and the two solution files. The app's form, the command's options and the setup page all come from its
description.

## A module

1. Make `Src/Modules/Modelr.Modules.Resize/Modelr.Modules.Resize.csproj`. It may reference only Core and the Kit:

   ```xml
   <Project Sdk="Microsoft.NET.Sdk">
     <ItemGroup>
       <InternalsVisibleTo Include="Modelr.Agent.Tests" />
     </ItemGroup>
     <ItemGroup>
       <ProjectReference Include="..\..\Modelr.Core\Modelr.Core.csproj" />
       <ProjectReference Include="..\..\Modelr.Kit\Modelr.Kit.csproj" />
     </ItemGroup>
   </Project>
   ```

2. Write the module. It needs a public constructor without parameters; the agent finds `Modelr.Modules.*.dll` by itself.

   ```csharp
   using Modelr.Core.Modules;
   using Modelr.Kit;

   namespace Modelr.Modules.Resize;

   /// <summary>A picture at another size.</summary>
   public sealed class ResizeModule : IModule
   {
       private static readonly Homebrew Ffmpeg = new("ffmpeg", "ffmpeg", "Install ffmpeg with Homebrew, if it isn't there already");

       public ModuleDescription Description { get; } = new("resize", "Resize a picture",
       [
           new("picture", "Picture", InputType.File) { Required = true, Accepts = ["png", "jpg"] },
           new("name", "File name", InputType.Name) { Required = true, NameFrom = "picture", NameSuffix = "-small" },
           new("width", "Width", InputType.Integer) { Default = "512", Min = 16, Max = 4096 },
       ])
       { Makes = ["png"] };

       public IReadOnlyList<IRequirement> Requirements { get; } = [Ffmpeg];

       public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
       {
           string output = run.NewOutput(run.Values.Text("name"), "png"); // never one that is taken
           int exit = await run.RunProgramAsync(new ProgramStart(Ffmpeg.Program(run),
               ["-i", run.Values.FilePath("picture")!, "-vf", $"scale={run.Values.Integer("width")}:-1", output]), cancellationToken);
           if (exit != 0)
               throw new ModuleFailedException($"The picture couldn't be resized (it ended with {exit}). The lines above say why.");
           run.Keep(output);
       }
   }
   ```

3. Add the project to `Modelr.slnx` **and** `Modelr.Agent.slnx`. Nothing else: the agent takes in every project in `Src/Modules`.
4. Add tests in `Tests/Modelr.Agent.Tests`. The contract tests already run against every module.
5. Add `Docs/modules/resize.md` and its row in [README.md](README.md), or `ModuleDocsTests` fails.

To try it: `./Scripts/run-agent.sh`, then `modelr make resize --help --port 5280`.

## Inputs

| Type | Takes | Also |
|---|---|---|
| `Text` | Up to 10000 characters. **The first Text input is the prompt**: several lines become several jobs | |
| `Name` | Letters, digits, `-`, `_`, up to 80 | `NameFrom`: a file input to suggest it from. `NameSuffix` |
| `Integer`, `Number` | | `Min`, `Max` |
| `Choice` | One of `Choices` | |
| `File` | A file's id. `run.Values.FilePath(id)` is where it is | `Accepts`, without dots. `Folders`: a folder can be sent too, as a zip |

Ids are lowercase letters, digits and dashes, and become options: `width` is `--width`. Not `times`, `ai-model`, `save-to`, `no-wait`,
`port` or `help`, which every module has. Labels are what a person reads, in the app and in `--help`.

An optional input left empty: `run.Values.Optional("scenario")` is null.

## AI models

List them in `Models`, the default first, each with `About` and the facts Size, Makes, License and From. What only one needs goes in
`ModelRequirements`, so choosing one doesn't download the others:

```csharp
public IReadOnlyList<IRequirement> ModelRequirements(string model) => model == "large" ? [LargeFiles] : [SmallFiles];
```

`run.Model` is the one chosen. Check the license before adding one.

## Rules

- Throw `ModuleFailedException` with what went wrong and what to do. Any other exception is logged as a bug in the module.
- Use `run.RunProgramAsync`, never `Process`: canceling then stops everything it started, and its downloads keep to the limit.
- Work in `run.WorkFolder`, which is deleted after. Only what is passed to `run.Keep` is a result, and it must be from `NewOutput`.
- Set `NeedsMemory = true` for a big AI model: Ollama's are unloaded first.
- Leave `Sharing` out unless it was measured to get along with others: [../agent/jobs.md](../agent/jobs.md#side-by-side). With
  `Sharing.Beside`, set `BesideNeedsBytes` to the memory it needs.
- Set `GivesWay = true` on a program that keeps many processors busy for long.
- Never call another module, and never log `run.Secret(...)`.
