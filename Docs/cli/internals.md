# How the commands are built

**Code:** `Src/Modelr.Cli`, with Spectre.Console.Cli. **Tests:** `Tests/Modelr.Cli.Tests`.

Commands hold no logic: they read what was typed, call [Modelr.Client](../client.md), and draw the answer.

| File | Holds |
|---|---|
| `Program.cs` | Ctrl+C, and which computer this is |
| `CommandLine.cs` | The list of commands, exit codes, and what goes to the screen |
| `Surroundings.cs` | What differs: `OnTheMac` (by port, agent commands only) and `OnThePc` (through ssh, with the app's settings) |
| `Commands/AgentCommand.cs` | The base: connects, runs, turns true or false into 0 or 1 |
| `Commands/AgentCommands.cs` | status, health, check, update, version |
| `Commands/MakeCommands.cs` | modules, make, setup |
| `Commands/QueueCommands.cs` | queue, pause, resume, cancel, results, save |
| `MakeOptions.cs` | Reads what follows `make <module>` |
| `ModuleHelp.cs` | `make <module> --help`, from the module's description |
| `Follow.cs` | Watching jobs: redrawn in a terminal, plain lines anywhere else |
| `Report.cs` | Draws `ReportLine`s, with bars and color |

## Why make reads its own options

A module's options are its inputs, and only the agent knows them. So `CommandLine` sets aside everything after `make <module>`, and
`MakeOptions` reads it against the description. **A new module or input needs nothing here.** The options every module has are
`MakeOptions.Shared`; no input may use one of those names, and a test checks every module.

## Adding a command

1. Write what it does in `Modelr.Client`, with its test.
2. Add the command. This is a whole one:

   ```csharp
   internal sealed class PauseCommand(IAnsiConsole console, Surroundings around) : AgentCommand(console, around)
   {
       protected override async Task<bool> RunAsync(AgentClient client, CancellationToken cancellationToken) =>
           Answers.Say(Console, await new AgentControl(() => client, Place.Log).PauseAsync(true), "Paused. A job that is running goes on to its end.");
   }
   ```

3. Add it in `CommandLine`: in `AddMaking` if it needs the app's settings, otherwise beside `status`.
4. Add it to [README.md](README.md), or `DocsTests` fails.

## Two builds

The project builds for `net10.0` (the Mac) and, on Windows only, for Windows with `Modelr.Platform`. `#if WINDOWS` is only in
`Program.cs`. Everything else is in both, so most tests run on Linux and the Mac too.

## The two names

The app is `Modelr.exe`, and Windows takes `modelr.exe` for the same name. So the program is `modelr-cli.exe`, and publishing also
makes `cli\modelr.exe`, a starter for `modelr-cli.dll` in the folder above. The installed app adds that `cli` folder to the
user's PATH each time it starts, and uninstalling takes it off (`Src/Modelr.Platform/CommandPath.cs`). On the Mac,
`Deploy/modelr` starts the current version's `modelr-cli`.

## Things to know

- `CommandLine.Screen` turns color off unless it is a real terminal. Left alone, Spectre.Console adds it on GitHub.
- Throw `MistypedException` for something typed wrong: its message is shown and the code is 2.
- An older Mac's `modelr` script calls `modelr-agent <command>`, which passes it to `modelr-cli`.
