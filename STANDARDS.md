# Modelr standards

How Modelr is built. Taken from Matt's other Avalonia apps (Klakr, NetWatchr, RingView, StreamWall) and ServerCenter's
agent, all equally good references. Where this is silent, do what they do. `BRIEF.md` says what to build.

## Layout

| Project | Target | Holds |
|---|---|---|
| `Src/Modelr.Core` | `net10.0` | The module contract, API types, queue and value rules, `DiagLog`, screen text. Pure: no packages, project references, native calls or files. |
| `Src/Modelr.Agent` | `net10.0` | The Mac program: API, queue, SQLite, running modules. Also runs on Windows for tests. |
| `Src/Modules/Modelr.Modules.<Name>` | `net10.0` | One project for each module. |
| `Src/Modelr.Files` | `net10.0` | The log file and whole-file writes, for the agent and the app. |
| `Src/Modelr.Client` | `net10.0` | Everything a person can do, for the app and the command lines alike: the agent's API, making, results, settings. No packages, screen or Windows code. |
| `Src/Modelr.Cli` | `net10.0` and Windows | The command line, `modelr-cli`, typed as `modelr`: which commands, and how they look (Spectre.Console). It comes in the agent's folder on the Mac, and in the app's on Windows, where it is built with `Modelr.Platform` and also makes things. A module's options come from its description, never from here. |
| `Src/Modelr.Platform` | Windows | `ssh`, updates, starting with Windows. |
| `Src/Modelr.App` | Windows | Avalonia app, `Modelr.exe`. Views and thin view models. |
| `Tests/<Project>.Tests` | | One for each project. |

- .NET 10 LTS only. Windows projects target `net10.0-windows10.0.26100.0`, minimum `10.0.19041.0`.
- Versions live only in `Directory.Packages.props`, checked against nuget.org before any change.
- `Directory.Build.props` holds the one version number, nullable, and warnings as errors.

## Modules

A module is one tool, complete in its own folder: what it takes and makes, what it needs installed, how it runs, its own
files, its tests.

- It references `Modelr.Core` and `Modelr.Kit` (shared ways to install things), never another module. It implements `IModule`.
- The agent finds modules by itself. Adding one touches only its folders and the
  two solution files. The app has no code for any
  module: it builds forms and setup pages from the description.
- A module that won't load or check shows as unavailable, with the reason. The others carry on.
- What it needs is a list of `IRequirement`s, each pinned to an exact version and safe to repeat, so install = repair. Two
  modules can share one; a new version gets its own folder, so changing it for one can't affect the other.
- Anything two modules need (running programs, downloads, naming, heat, memory) belongs to the agent, written once.
- A requirement looks for an earlier install first (`context.EarlierInstall`) and uses it as it is when it is the pinned
  version. When it isn't, its `Describe` says "Update ... in ...", and `EnsureAsync` updates it where it is.
- A module that uses AI models lists them in `Description.Models`, the default first, each with `About` and the facts Size,
  Makes, License and From. Whatever only one model needs goes in `ModelRequirements(id)`, never in `Requirements`.
- Every download goes under the one speed limit: through `Download` in the agent, or, for a program, the relay it is given.
- Modules never call each other. Joining them up is a workflow that passes results along.
- The contract tests run against every module found.

| Module | Takes | Makes | Needs |
|---|---|---|---|
| Image | Prompt | 1024x1024 picture | mflux and its model (15 GB) |
| Sound | Description, seconds, how many, effect or music, once or loop | Trimmed, leveled WAVs | Stable Audio 3 and its larger model, ffmpeg |
| 3D model | Picture | Textured `.glb`, and the picture without its background | pixal3d.cpp and its models (8.4 GB) |
| Game-ready | `.glb`, triangles, height | Light `.glb` | Blender 5.3+, its Python script |
| Video | Prompt, optional starting picture | 4 second clip | ltx-2-mlx and its model (75 GB), ffmpeg |
| Voice | A line, a recording of a voice and its words, takes, intensity, effect | Trimmed WAVs of the same loudness | mlx-audio, Qwen3-TTS (4.5 GB) or Chatterbox (3.2 GB), ffmpeg |
| Voice design | A description of a voice, what it says, how many | Recordings of new voices, with their words inside, for Voice | mlx-audio, Qwen3-TTS VoiceDesign (4.5 GB), ffmpeg |
| Playtest | A game's playtest build (`.zip`), what to test, how many runs | A report (`.html`) and its data (`.zip`) | Nothing |

**A game for Playtest** is a zip with `playtest.json` at the top: `contract` (1), `name`, `version`, `platform` (`macos-arm64`),
`program`. It is started with `-batchmode -nographics -logFile - -playtest <plan.json> -playtest-out <folder>`, prints
`[playtest] progress 42` as it goes or `[playtest] failed: why`, writes `result.json` and ends with 0. The records in
`Modelr.Modules.Playtest/Contract.cs` are the files. Nothing about one game belongs in the module.

## Code

- **Wiring by hand, no container:** `AgentHost` and `AppHost` build everything through constructors. Outside things sit
  behind small interfaces, so tests pass fakes.
- **MVVM:** CommunityToolkit.Mvvm, `[ObservableProperty]` on partial properties, `[RelayCommand]`, compiled bindings. View
  models never reference views. What the screen says is decided in Core.
- **Logic:** a view model or a command only gathers what was typed and shows the answer. What is done with it is in
  `Modelr.Client`, once, so the app and the command lines can't differ. A module's own work stays in the module.
- **Shared files:** the app and a command line can be open at once. Settings change through `Preferences`, and the record of
  results through `ResultFiles`: both take a lock and start from what is saved now.
- **Look:** `FluentTheme`, always dark, small style classes in `App.axaml`.
- **Logging:** only through typed `DiagLog` methods, which redact. UTC times. No free-form log strings.
- **Errors:** catch what you expect, by type. An empty catch says why it's safe. Messages say what went wrong and what to
  do. `OperationCanceledException` means canceled, not failed.
- **Programs:** `ProcessStartInfo.ArgumentList`, never a shell string.
- **Waiting:** never `.Result`, `.Wait()` or `Thread.Sleep` where a screen or queue waits. `TimeProvider` for the time.
- **Style:** file-scoped namespaces, braces on their own line and none around one-line bodies, `sealed` by default, records
  for data, `_camelCase` fields, `var` only when the type is obvious, 120 characters. `<summary>` comments say why.
- **Text:** ASCII and US English everywhere, checked by tests.

## Tests

- xunit.v3 and AwesomeAssertions: `dotnet test --solution Modelr.slnx`. Names are sentences: `ACanceledJobLeavesNothingRunning`.
- Handwritten fakes, no mocking library. The agent is tested by running the real one on a free port.
- `Modelr.Agent.slnx` is the part that builds on a Mac or Linux. Add a module to both solutions.
- Screens use `Avalonia.Headless` through a `UiHarness` that really clicks and types. A test never runs a button's command
  itself, and every button is clicked by one (`ConventionTests`). Not `Avalonia.Headless.XUnit`, which
  breaks on xunit.v3 4.

## Public repo

- No address, user, alias, computer name or personal folder in any file, not even as a default or example. They are
  settings. `gitleaks` checks before each commit and in CI.
- **On the PC:** settings and logs in `%APPDATA%\Modelr\App` (`\Dev` for a dev copy), secrets in Windows Credential Manager.
  Nothing in `%LOCALAPPDATA%\Modelr`: Velopack owns and deletes it.
- **On the Mac:** the agent keeps secrets, such as a Hugging Face token, in `data/secrets`, readable only by its user. The app
  sends one once and can remove it; nothing reads one back. Modules get it through `IModuleContext.Secret`, only to
  download, and never log it or put it on a command line.

## Releases

- Velopack for the app, and the agent for `osx-arm64` on the same GitHub release, published when the version is bumped.
- The agent updates itself without `sudo`: download, check, wait for the running job, swap, restart. `Deploy/start.sh` runs
  it and goes back if the new one doesn't prove itself. Keep that script small: it is what rescues everything else.
- Database changes only ever add, so the version before still works after going back.
- `Tests/install-test.sh` does a real install, update and recovery on a Mac in CI.
- Matt makes every commit. Stage the work and hand him one `git commit -m "..."` line.
