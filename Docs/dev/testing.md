# Testing

```bash
dotnet test --solution Modelr.slnx           # everything, on Windows
dotnet test --solution Modelr.Agent.slnx     # what runs on the Mac: also on Linux and macOS
```

xunit.v3 test projects are programs, so one can be run by itself, and in part:

```bash
dotnet build Modelr.slnx -c Release
Tests/Modelr.Cli.Tests/bin/Release/net10.0/Modelr.Cli.Tests.exe -class Modelr.Cli.Tests.MakingTests
```

## Which tests cover what

| Project | Covers |
|---|---|
| `Modelr.Core.Tests` | Rules, words, and the conventions (`ConventionTests`, `DocsTests`) |
| `Modelr.Client.Tests` | What a person can do, with the real agent, and two programs at once |
| `Modelr.Cli.Tests` | What is typed, exit codes, output |
| `Modelr.Agent.Tests` | The agent and every module |
| `Modelr.App.Tests` | The window, really clicked |
| `Modelr.Platform.Tests` | ssh, registry, starting with Windows |

## What there is to use

| | |
|---|---|
| `LocalAgent` | The real agent, on this computer. `await LocalAgent.StartAsync()` |
| `ScriptedAgent` | Answers what a test says: `("GET /status", [first, second, 503])` |
| `FakeModule` | A module that does as told: `do` is `write`, `fail`, `sleep`, `progress` and more. `sleep`, `progress` and `chatty` go on for 2 minutes and make nothing: cancel them |
| `TestApp`, `UiHarness` | The window without a screen: `Click`, `Type`, `UntilAsync` |
| `LocalSite.Start()` | A web server on a port that is really free |
| `TestFolder.DeleteAsync` | Deletes a folder something may still hold for a moment |

## Before staging

1. All of `Modelr.slnx`.
2. Linux: `docker run --rm -v <repo>:/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 sh -c 'cp -r /src /w && cd /w && dotnet test --solution Modelr.Agent.slnx'`
3. `gitleaks git . --staged --config .gitleaks.toml`
4. With `GITHUB_ACTIONS=true CI=true` set, if something that writes to a terminal changed: some packages behave differently there.

## Real tools

| Variable | Runs |
|---|---|
| `MODELR_BLENDER=<path>` | Game-ready's Blender script, and the Blender module, for real |
| `MODELR_SCREENSHOTS=<folder>` | Saves a picture of every page |

## Trying it by hand

An agent on the PC, with the fake modules. What it makes is in `artifacts/agent`:

```bash
./Scripts/run-agent.sh 5299
modelr make fake "anything" --save-to out --port 5299
```

## Rules

- Names are sentences: `ACanceledJobLeavesNothingRunning`.
- Handwritten fakes, no mocking library. Never wait a fixed time for something: wait until it is so.
- A test that fails now and then is a real bug until shown otherwise: force it with a test that fails on the old code. [quirks.md](quirks.md)
