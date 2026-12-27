# Progress

**Now:** 0.11.0, released 2026-12-20, app and agent. Matt uses it every day on the real Mac: Image, 3D model, Game-ready
and Sound all make things. Everything can be cleaned up (results, recent, finished jobs, files on the Mac).

**Playtest works on the real Mac,** 2026-12-24 (0.12.0): 20 runs of a real game in 25 seconds. Modules can see the
heat (`IModuleContext.Heat`), so it plays fewer at a time before the agent has to stop it; that has not happened there yet.

**0.13.0:** every form has "Save to, on this PC": the folder those results go to, remembered for each module. The app keeps it by
job (`ResultFiles.SendTo`), and the agent now says which job made a file, so update both. A folder that has gone away by then:
the usual results folder, and a message.

**0.14.0, Voice lines** (built 2026-12-24, not tried on the real Mac yet): a script, one line each, in the voice of a short
recording. Two models through mlx-audio: Qwen3-TTS for everyday lines, Chatterbox for dramatic ones.

**0.15.0, Voice design** (built 2026-12-24, not tried on the real Mac yet): new voices from a description. The one kept is used as
Voice lines' recording; its words are kept inside the WAV (`Speech.WordsInAsync`), so they needn't be typed. What both share
(mlx-audio, running it, trimming, loudness) is `Speech` in the Kit. 0.15.2 keeps takes shorter than 0.4 seconds, such as a
grunt: ffmpeg finds no loudness in so little sound, so they had been left out as silent.

**Now: a command line for everything** (decided 2026-12-26). `modelr-cli.exe` on Windows, typed as `modelr`, runs every module.
The desktop app and it share one client library with no screen code, over the agent's API; the Mac's commands are built the same
way. Both use Spectre.Console and hold no logic. The GUI keeps the name Modelr on both, so a Mac one (`Modelr.app`) could come later.

1. Golden tests of what it does now, in `Tests/Golden` (done). They don't cover `modelr health` live in a terminal.
2. The logic moved out of the view models and the Mac's commands into `Src/Modelr.Client` (done; no release, as
   nothing a person sees changed). Settings and saved results are safe with two programs open (`SharingTests`). Setting up the
   connection stays in the app: it is only done once, on Windows. The app still watches an agent update by itself, as it redraws.
3. The Mac's commands on Spectre.Console, in `Src/Modelr.Cli` (done in 0.16.0, waiting on Matt). Same commands, exit codes and
   words; only the help, a mistyped command and `modelr-agent`'s own usage read differently. An older Mac's `modelr` script calls
   the agent, which hands the command to `modelr-cli`, until the new version proves itself and replaces the script.
4. The Windows command line (built for 0.17.0, waiting on Matt). `modelr make <module>` takes each module's own inputs as options, so
   a new module needs nothing here. It ships inside the app; the installed app adds its `cli` folder to the user's PATH at each start
   and uninstalling takes it off (`CommandPath`). `cli/modelr.exe` starts `modelr-cli.dll` in the folder above: beside `Modelr.exe`
   it would have the same name. A copy run from the code uses the Dev settings, as the app's does. While jobs are queued and their
   folder recorded, `ResultFiles.QueuingAsync` keeps the other program from saving a quick result in the wrong folder.
5. Delete `Tests/Golden` and its lines in the two test projects.

**Next, waiting on Matt:** making 100+ models in one go. Prompts already batch (one per line, one job each); pictures don't,
as each job takes one file. Offered on 2026-12-20, no answer yet: choose many files at once (one job each), chained steps
(prompts to pictures to 3D models to game-ready), or a `modelr queue` command on the Mac. Ask which, and what the models are
made from, before building.

| Phase | | Status |
|---|---|---|
| 1 | Agent and queue, with a fake module | Done, 2026-12-17 |
| 2 | Install and update on the Mac, real heat and health | Done, 2026-12-17 (0.1.0 on the real Mac) |
| 3 | The app and its connection | Done, 2026-12-17 (0.2.0, 0.3.0). New look in 0.8.0 |
| 4 | Image, Sound, 3D model, Game-ready, Video | Done, in daily use on the real Mac from 2026-12-20. Video not tried there yet |
| 5 | Overnight runs | Not started: making many at once (above) comes first |

## How a session goes

- Matt makes every commit. Stage the work, run the checks below, and hand him one line:
  `git -C <this folder> commit -m "..."`, with its real path (single line, imperative, no trailers). He answers "Committed".
- Then push, and watch Release, CI and Mac (`gh run watch`). Report the result; the Mac run often waits for a GitHub Mac, and
  is sometimes canceled for want of one: rerun it.
- A change to the app or agent bumps the version (`Scripts/bump-version.sh Patch|Minor`), or the release does nothing. Check
  `gh release view vX.Y.Z` before reusing a version that failed to publish.
- After a release Matt updates the app (it offers), then the agent (Settings), as agent changes need it.
- Checks before staging: `dotnet test --solution Modelr.slnx`; Linux with
  `docker run --rm -v <repo>:/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 sh -c 'cp -r /src /w && cd /w && dotnet test --solution Modelr.Agent.slnx'`;
  `gitleaks git . --staged`.
- Programs can behave differently on GitHub (0.16.0's first release failed on it: Spectre.Console adds color there). Also run
  the tests with `GITHUB_ACTIONS=true CI=true` set when a package that writes to the terminal is added or bumped.
- To see the screens: `MODELR_SCREENSHOTS=<folder>` and run `EveryPageShowsWithSomethingOnIt`. Blender's real test:
  `MODELR_BLENDER=<path to blender.exe>` (5.2 is installed on the PC).
- The app's log, to read when Matt reports something: `%APPDATA%\Modelr\App\logs\modelr.log`. "The window was busy for N s"
  there means a freeze.

## Known quirks

- Intermittent test failures on GitHub's Windows machines have twice been real races in the app, not flaky tests: find the
  race and write a test that forces it, failing on the old code, before calling it fixed.
- 0.15.1 (2026-12-24) fixes a third: a late list of files could take a new result off the list. Several more were in the tests
  themselves (a tooltip or a button still off taking a click, a port taken (`LocalSite` now tries another), a leftover event taking the window thread). Not
  explained: 0.15.0's first release run, "Waited too long until it connects". A wait that runs out now says how things stood. Nor for certain:
  `ModelFilesAreCheckedAndADamagedOneIsNeverKept` failing once on Linux on 2026-12-26, before `LocalSite`; its message was lost.
- 0.16.0: from the golden tests on, GitHub's Windows machine stopped answering in 6 of 10 test runs, with no log at all. Not since:
  `ProcessTable` went by parent numbers alone, which Windows gives out again, so the agent could end programs that weren't its
  own (`ProcessTableTests`). Only the agent on Windows, so only tests.
- 0.16.1: a message on Results was wiped at the next look at the list, so "couldn't be saved in ..." was gone in seconds and
  "couldn't be deleted on the Mac" was never seen (`ResultMessageTests`).
- Every workflow job has a time limit (20 to 45 minutes), after a release once hung in its tests for over 15.
- Blender (5.2 on Windows) now and then crashes in OpenVDB while rebuilding a surface; Game-ready tries once more.
- The progress bars' shares are estimates from each tool's source, not timed on the Mac.

## Releasing

1. `Scripts/bump-version.sh`, commit, push. `release.yml` tests and publishes it in a few minutes.
2. The app updates itself. Then Settings > Update for the agent, or `~/modelr/modelr update` on the Mac.

To try the agent on the PC with fake modules instead: `Scripts/run-agent.sh`.

## To check on the real Mac

- Whether the agent comes back after the Mac restarts.
- Heat under a real load: GitHub's Macs are virtual, so they prove little about it.
- Unloading Ollama's models before a module that needs the memory.
- Voice design, and using one of its voices in Voice lines.
- Voice lines with both models: how they sound, how long a line takes, and the effects.
- Video, and the first FBX through Game-ready with Blender 5.3.
- Whether the window still freezes during a long run (the log says), and how the progress bars' shares match real jobs.

## How modules pin what they install

- Source code at an exact commit, Python packages from a lock file with hashes, model files by revision with checksums.
- Sound's packages are locked as they were on the day of its pinned commit (2026-11-25), so they match what the old script ran.
  Its model is Stability AI's, under their community license.
- The voice modules' packages (`Modelr.Kit.Speech.lock.txt`) are locked as they were on 2026-12-24. mlx-audio downloads
  Chatterbox's speech tokenizer by itself as it loads, so Modelr downloads it first, pinned, and Voice's script hands it over;
  the tool runs with downloads turned off.
- 3D model builds pixal3d.cpp from source. Its models are MIT, apart from the image encoder (Meta's DINOv3 license).
- Game-ready takes a GLB or an FBX and saves the result as the same type, its baked textures inside either way (Matt,
  2026-12-20). An FBX keeps its direction; a GLB is turned around, as the 3D model generator makes everything face backwards.
  Blender's surface rebuilding crashes now and then at random (seen on Windows with 5.2), so a crash is tried once more.
  GameReadyTests runs the script for real wherever MODELR_BLENDER names a Blender program.
- Game-ready runs the old script's own Blender script, lifted out unchanged apart from spelling. Tried here with Blender 5.2 on
  an existing model: 87 MB to 3.7 MB in 48 s. It asks for Blender 5.3 or newer, as the script did.
- Video's model (75 GB) needs a Hugging Face account that has agreed to Lightricks' license. Its checksums are only shown to
  such an account, so they are read at setup from the pinned version. A stopped download carries on where it was.

## What the old script installed

The Mac already has every tool, in `~/ai-studio`, and Matt won't install them again. Each module looks there first (the folder
is an agent setting):

- The same version: used as it is, nothing installed.
- Another version: setup offers "Update ... in ~/ai-studio ...", done in place, only when agreed. Source code moves to the
  pinned commit, and what was built from it is built again. mflux is updated in its own uv folder.
- Homebrew programs (Blender, ffmpeg, cmake, uv): Homebrew updates them. Blender installed another way is left alone, with a
  message.
- AI models: used if all their files are there. Their versions aren't compared: the old script pinned the same ones.

## The download speed limit

Settings > Agent on the Mac. One limit for everything the agent downloads at once, 800 megabits a second unless changed.
Programs it starts (Homebrew, git, uv, Python packages, the tools' own model downloads) are pointed at a relay inside the agent
that slows them to it; it only passes encrypted web connections, and listens on the Mac itself only. Tried with real curl and
git through it: 1.99 MB/s against a limit of 2.

## AI models

Each module lists the models it can use in its description (`Models`), each with a line about it and facts: size, what it
makes, license and where it comes from. The first is used unless another is chosen. What a model needs beyond the module's
shared requirements goes in `ModelRequirements(id)`, so each model is set up on its own, only when chosen. The agent reports
which are set up; the app shows the model on Make, as a choice when there are several, and remembers the last one chosen for
each module. The job records its model.

Adding a model to a module later is one entry in its `Models` and its requirements; the app needs nothing new. Voice has
two models, Image, Sound, 3D model and Video one each; Game-ready and Playtest use none.

## Cleaning up

- The Mac keeps the module and prompt with each result file, so results outlive their jobs: clearing the queue's history
  leaves them. The agent lists its files, deletes one unless a job still waiting needs it, and clears finished jobs.
- Results show what is on the Mac and what was saved here, even once gone from the Mac ("Only on this PC"). "Remove" takes
  one off the list here; "Delete on Mac" deletes it there; "Free up the Mac" deletes there what is saved here, after asking.
- One way only: a result whose file is deleted or renamed in the folder goes from the list and isn't downloaded again; files
  put in the folder by anything else are never shown. Removed ones are remembered in results.json on this PC.
- The newest beside Make: an "x" on each, and "Clear". The queue's finished jobs: an "x" on each, and "Clear".
- The Mac page lists every file there, made or sent from the PC, with sizes: "Mark all", "Delete marked", after asking.

## Files and names on Make

- A file from this PC is only chosen when picked; clicking Make it sends it first, once, then queues. The choice is kept for
  the session, offered in every input that takes its type, and survives the form being built again.
- Make's form used to be wiped whenever the modules were read again (after a setup, or a reconnect): fixed.
- A module's name input can say which file input its name starts from (`NameFrom`) and what to add (`NameSuffix`, such as
  "-game"); otherwise the name comes from the prompt's first words. Left empty, the suggestion is used, one for each prompt.

## Progress

`ProgressLines` (Kit) reads the bars Python tools draw and "step 3/8" lines, as a share of the whole job. Each module knows
its tool: Image counts mflux's 4 steps; Sound gives each version its share; 3D model follows pixal3d.cpp's own
"[flow] 3/12" line through its four passes, the detailed shape getting most of the bar; Video follows ltx-2-mlx's "Denoising"
bar through its two stages; Game-ready goes by what the Blender script says it has done. The shares are estimates from the
tools' source, not timed on the Mac: adjust them once real jobs have run.

## The look: Darkroom

Agreed with Matt on 2026-12-17, from the mock-ups on the design canvas, with blue in place of their amber.

- A dark studio where the work is the brightest thing on screen. One blue (#2563EB) for actions and where you are.
- Each module has a small color of its own (`ModuleTint`), on its results, jobs and in the rail. A module it doesn't know is
  gray, so a new one needs nothing there.
- A side rail instead of tabs: the pages, the tools, and the Mac in short (connection, heat, graphics, memory). Beside Make:
  what is being made, what is next, and the newest results.
- Inter for text (the Avalonia.Fonts.Inter package) and Space Grotesk for titles (in Assets/Fonts, with its license). Both are
  under the SIL Open Font License.
- `EveryPageShowsWithSomethingOnIt` saves a picture of each page when MODELR_SCREENSHOTS names a folder.

## Left for later

- Temperatures, fan speed and power on the gauges: macOS only gives these to an administrator through its own tool. Look for
  another way on the real Mac.
- An undo for results removed from the list ("show removed"), if Matt asks.
- Secrets in Windows Credential Manager: still nothing secret is kept on the PC. The Hugging Face token goes straight to the
  Mac, typed into the app once.

## Decisions

- **2026-12-17:** the app only writes its own marked section at the end of the SSH config, after showing it, with a backup.
- **2026-12-17:** passwords are only ever typed into ssh's own window, never into the app.

- **2026-12-17:** modules are compiled into the agent and found by file name, so adding one changes no shared code.
- **2026-12-17:** if a module won't stop when its job is canceled, the queue pauses rather than risk running two jobs at once.
- **2026-12-17:** installing on the Mac comes before the app (Matt), so the app is built against the real agent.
- **2026-12-17:** releases are tested and built on Linux and don't wait for GitHub's Macs, which are in short supply (Matt).
- **2026-12-17:** the agent looks for updates every hour but installs one only when asked.
- **2026-12-17:** an agent that doesn't know a request gets a message in the app, never a crash (Matt). Anything unexpected in
  a screen is logged and shown, and the app carries on.
- **2026-12-17:** a download speed limit for everything, set in the app (Matt: the Mac is first behind the firewall).
- **2026-12-20:** the window must never freeze while the Mac works (Matt: the file list on Make froze it for minutes during
  a run of 3D models). The likely cause, a screen update for every line a tool prints, is fixed but wasn't seen happen in
  a test, so the log now says when the window was busy for more than 2 s.
- **2026-12-17:** the window always comes back where it was, at the size it was: not a setting (Matt).
