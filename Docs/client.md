# The shared library: Modelr.Client

Everything a person can do is here once. The app's view models and the commands gather what was typed, call this, and show the
answer. A future Mac app would do the same. It has no packages, no screen and no Windows code, and `ConventionTests` checks that
neither the app nor the commands queue, send or save anything themselves.

**Code:** `Src/Modelr.Client`. **Tests:** `Tests/Modelr.Client.Tests`, against the real agent on this computer.

## What to call

| To... | Use |
|---|---|
| Queue something, or set a module up | `Making` |
| Save, list, remove or delete results | `ResultKeeper` |
| Pause, cancel, move, clear, or change the agent's settings, token or version | `AgentControl` |
| Know whether a module can be used, and what is missing | `Readiness` |
| Turn a typed path or name into a file | `FileChoice.FindAsync` |
| Say how the agent is, in lines | `AgentReport` |
| Update the agent and follow it through its restart | `AgentUpdate` |
| Follow jobs to their end and save what they made | `JobFollower` |
| Connect once, for one thing | `AgentConnection` |
| Stay connected, as the app does | `AgentLink` |
| Read or change settings on this PC | `Preferences` |
| Try out heroes and rules of a game that describes them | `Lab.LabSession`: [app/fight-lab.md](app/fight-lab.md) |
| Keep what to print and what was printed | `Prints.PrintList`: [app/prints.md](app/prints.md) |
| Get all of it without a window | `Workplace` |
| Make one plain API call | `AgentClient` |

## Example: make something and wait for it

This is all `modelr make` does, apart from reading options and drawing:

```csharp
using var place = new Workplace(AppPaths.ForCurrentUser(dev: false), "my-tool"); // names its log
using AgentConnection connection = await AgentConnection.OpenAsync(place.Preferences.Current.Connection, SshTunnel.Open, token);

ModuleView image = (await connection.Client.ModulesAsync(token)).Single(m => m.Id == "image");
MakeOutcome made = await place.Making.MakeAsync(connection.Client, new MakeRequest(image.Description!)
{
    Values = new Dictionary<string, string> { ["prompt"] = "a red fox\na blue whale" }, // two lines, two jobs
    SaveTo = @"D:\Games\Art",
    Remember = false, // leave the app's form as it is
}, Console.WriteLine, token);
if (made.IsProblem)
    return; // made.Message says why, and made.Fields which input is wrong

bool worked = await new JobFollower(connection, place.Keeper, now => { }, line => Console.WriteLine(line.Text))
    .RunAsync([.. made.Queued.Select(j => j.Job.Id)], token);
```

## Things to know

- `MakeAsync` can queue some jobs and then be refused. `Queued` holds those even when `IsProblem` is true: they still run.
- `AgentException` means the agent answered, and said no. `AgentControl.IsLost(exception)` means it couldn't be reached.
- `AgentConnection.Client` is another object after `ReopenAsync`. Ask for it each time, and don't keep it.
- An empty `SaveTo` means the results folder. A path has to be a whole one: a command resolves `foxes` itself first.
- Words shown to a person come from here or from Core, so both front ends say the same.

## Adding something a person can do

1. Write it here, returning what happened in words (`Answer<T>`, `MakeOutcome` or `ReportLine`).
2. Test it here with `LocalAgent`, the real agent; or with `ScriptedAgent` for answers it seldom gives.
3. Add the button in the app and the command in `Modelr.Cli`, each only calling it. [cli/internals.md](cli/internals.md)
