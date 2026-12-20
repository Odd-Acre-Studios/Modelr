# Progress

**Now:** 0.11.0: everything can be cleaned up, one thing at a time or all at once. Results can be taken off the list or
deleted on the Mac; a result whose file is deleted from the folder goes, for good; the newest beside Make and the finished
jobs can be cleared; files on the Mac are marked and deleted from the Mac page. Also the queue showing stale jobs: an update
that waited for a job's output could come back after a newer one and put its older lists over it.

| Phase | | Status |
|---|---|---|
| 1 | Agent and queue, with a fake module | Done, 2026-12-17 |
| 2 | Install and update on the Mac, real heat and health | Done, 2026-12-17 (0.1.0 on the real Mac) |
| 3 | The app and its connection | Done, 2026-12-17 (0.2.0, 0.3.0). New look in 0.8.0 |
| 4 | Image, Sound, 3D model, Game-ready, Video | All built, 2026-12-17, with use as input, using what the old script installed. None tried on the real Mac yet |
| 5 | Overnight runs | |

## Releasing

1. `Scripts/bump-version.sh`, commit, push. `release.yml` tests and publishes it in a few minutes.
2. The app updates itself. Then Settings > Update for the agent, or `~/modelr/modelr update` on the Mac.

To try the agent on the PC with fake modules instead: `Scripts/run-agent.sh`.

## To check on the real Mac

- Whether the agent comes back after the Mac restarts (installed 0.1.0 on 2026-12-17, not restarted yet).
- Heat under a real load, and graphics use: GitHub's Macs are virtual, so they prove little about either.
- Unloading Ollama's models, with the first module that needs the memory.
- That the AI tools can use the graphics when started at boot with nobody signed in: the first picture shows it.
- Image downloads its 15 GB model on the first picture, not during setup, as the old script did.

## How modules pin what they install

- Source code at an exact commit, Python packages from a lock file with hashes, model files by revision with checksums.
- Sound's packages are locked as they were on the day of its pinned commit (2026-11-25), so they match what the old script ran.
  Its model is Stability AI's, under their community license.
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

Adding a model to a module later is one entry in its `Models` and its requirements; the app needs nothing new. Every module
has one model today; Game-ready uses Blender and lists none.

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
- Downloads, Homebrew, `uv` and pinned source code as ready-made requirements, and the Hugging Face token: with the first
  module that needs them.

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
