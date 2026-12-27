# Showing how far a job is

A module reports a whole number from 0 to 100 with `run.Progress(40)`. One that never does still gets a bar that moves, in the app.

**Code:** `Src/Modelr.Kit/ProgressLines.cs`. **Tests:** `ProgressTests` in `Tests/Modelr.Agent.Tests`.

`ProgressLines` reads it from a tool's output: the bars Python tools draw (`45%|####  | 9/20`), and `step 3/8`.

```csharp
var progress = new ProgressLines(run, steps: 4); // only a bar of 4 steps counts, not the one for loading
await run.RunProgramAsync(program, cancellationToken, line =>
{
    if (progress.Read(line)) // false for a bar redrawn at the same place
        run.Say(line);
});
```

| To... | Use |
|---|---|
| Give one step a part of the bar | `new ProgressLines(run, 10, 60)` |
| Count only one of several bars | `only: "Denoising"` or `steps: 4` |
| Follow a bar that starts again for each stage | `passes: [55, 45]` |
| Say a step began, when its tool says nothing | `progress.Start()` |

The parts each module gives its steps are estimates from the tools' code, not timed on the Mac. Correct them when real jobs show otherwise.
