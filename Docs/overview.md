# Overview

Modelr runs AI tools on an Apple silicon Mac, from a Windows PC. The Mac does the work and keeps the queue, so it carries on
when the PC is off.

## The parts

| Part | Where it runs | What it does |
|---|---|---|
| Agent, `modelr-agent` | Mac, always on | Keeps the queue, runs modules, serves the API on its own `127.0.0.1` |
| Modules | Inside the agent | One tool each: Image, Sound and so on |
| App, `Modelr.exe` | PC | Forms, queue, results, gauges, settings |
| Command line, `modelr` | PC and Mac | The same from a terminal. On the Mac it only looks after the agent |

## What happens when you make something

`modelr make image "a red fox"`, or **Make it** in the app, does exactly this:

1. **Client** (`Making.MakeAsync`) checks the values, sends any file from the PC, and splits several prompts into several jobs.
2. It asks the **agent** to queue each one: `POST /jobs`. The agent checks the values again and stores the job.
3. The agent's **queue** (`JobEngine`) starts it when nothing else runs, or only what [it can share with](agent/jobs.md#side-by-side), the Mac isn't hot and nothing it waits for is running.
4. The **module** runs its tool, reports progress, and keeps the files it made.
5. The PC sees that the job is done, and the **client** (`ResultKeeper`) downloads each file into the right folder.

If the PC goes away after step 2, steps 3 and 4 still happen. Step 5 happens when the app is next open, or with `modelr save`.

## Which code holds what

| Project | Holds | More |
|---|---|---|
| `Src/Modelr.Core` | Types and rules everyone shares. No packages, files or screen | |
| `Src/Modelr.Agent` | The Mac program: API, queue, storage, updates | [agent/jobs.md](agent/jobs.md) |
| `Src/Modules/Modelr.Modules.*` | One project for each module | [modules/README.md](modules/README.md) |
| `Src/Modelr.Kit` | What modules share: installing, downloads, progress, speech | [modules/requirements.md](modules/requirements.md) |
| `Src/Modelr.Client` | Everything a person can do, for the app and the commands alike | [client.md](client.md) |
| `Src/Modelr.App` | The window: views and thin view models | [app/look.md](app/look.md) |
| `Src/Modelr.Cli` | The commands: what is typed and how it looks | [cli/internals.md](cli/internals.md) |
| `Src/Modelr.Molds`, `Molds` | Windows only: pottery molds, and the geometry behind them | [dev/moldkit.md](dev/moldkit.md) |
| `Src/Modelr.Platform` | Windows only: ssh, updates, PATH, starting with Windows | [connection.md](connection.md) |
| `Src/Modelr.Files` | The log file, safe file writes, locks between programs | [pc-files.md](pc-files.md) |
| `Deploy` | Installing, starting and rescuing the agent on the Mac | [agent/updates.md](agent/updates.md) |

## Words

| Word | Means |
|---|---|
| Module | One tool, such as `image`. Its id is what you type |
| Input | One thing a module asks for, such as `prompt`. Its id is its option: `--prompt` |
| AI model | What a module generates with. Not to be confused with a 3D model, which is a file |
| Requirement | Something a module needs installed, pinned to a version |
| Job | One run of a module, or one setup of it |
| Result | A file a job made |
