# Handoff, 2027-01-01

What the last session knew that wasn't written anywhere else, for whoever goes on. What is going on is in [PROGRESS.md](../PROGRESS.md), and
it stays the page to keep up to date; delete this one once its points are done or moved. This repo is public, so paths on Matt's computer
are only described here.

## Where the 3D-print work stands

| Step | State |
|---|---|
| 1. Prints page | Released in 0.22.0. Matt hasn't said how it is yet |
| 2. The settings really used | Not started. Waits for Matt's go-ahead, and for a sliced print open in Bambu Studio |
| 3. Molds page | Released in 0.23.0. Every check on the computer passes. Nothing has been printed |
| 4. The printer's status | Not started |

Next, in order:

1. Ask Matt three things: does **Open in Bambu Studio** work (it was never tried for real, only its start command was confirmed); does the fit test
   slide together by hand; did the window come back maximized after an update.
2. Change the gaps in `Settings.cs` of MoldKit if the fit test says so. They were chosen by reasoning, not by printing.
3. Step 2, then step 4, stopping after each.

The workflows were merged into one `ci.yml` in `2e31103`. Its first run passed and released nothing, as it should. **Packing and publishing have not run
in it yet**: watch the first new version closely.

## What was found out for steps 2 and 4

- While Bambu Studio is open it keeps a copy of its project in the temporary folder, under `bamboo_model`, by day and time. In it,
  `Metadata/project_settings.config` has all 644 settings, and `slice_info.config` the time and weight. They seem to go when Studio closes.
- A copy with gcode in it proves that it was sliced, not that it was printed.
- What is sent with Studio's Print button goes to storage inside an H2D that other programs can't read.
- Reading the printer's status over MQTT on the local network is said to work without Developer Mode. Nobody has checked. It needs the printer's access code: Matt
  types it into the app, and it belongs in Windows Credential Manager, never in a file.
- On Matt's PC, Windows opens 3MF and STL files in another program, so Studio is started by its path. Studio lets several copies of itself run.

## Decisions not written down before

- Printing and queuing stay in Bambu Studio: replacing it "would be chaos". Modelr keeps the list, the notes and the links.
- Molds may be public. "The idea was public", and the shape is Matt's own: a ball with the top and bottom cut flat, for a soup mug or bowl.
- The Mac workflow needn't be watched or finish, for a release or otherwise.
- The molds are only in the app. Whether they should be a command too was never asked.
- Of three voice samples, only the one from Voice design "sounds not AI" to Matt. Both copied voices did. So start a new character with Voice design. Whether Voice
  lines keeps that quality when it copies a designed voice is still to be heard.

Now in [dev/decisions.md](dev/decisions.md): a release waits for the checks.

## Tried and given up

- Molds in OpenSCAD: never quite worked.
- The mold kit's first sizes: many were the same as in the mold that gave the idea, so all were designed again. Don't bring them back.
- A lid that locks counterclockwise: tightening the nut would have opened it.
- Building Manifold with MSYS2: not needed, Visual Studio's compiler does it.

## Known bugs and doubts

- The mold checks don't look for steep overhangs. The parts of one sample were measured: only small ones, on the thread, the lid's cones and the foot of the ball.
- A fresh copy of the repo, built in the temporary folder, gave 3 warnings that nobody read. The usual build gives none.
- Strange or rare failures, and the failing processor of Matt's PC: [dev/quirks.md](dev/quirks.md). After it is replaced, try Game-ready's Blender step again.
- What was never tried on the real Mac is listed in [PROGRESS.md](../PROGRESS.md).

Open questions to Matt, older: playtests taking turns; which things only the app does should be commands; making 100+ at once; real
numbers for how much sharing slows a playtest; whether Klakr should get the same fix for its window.

## What it uses outside its own folder

| What | Needed? |
|---|---|
| `%APPDATA%\Modelr`: settings, prints and their files, logs; `Dev` is for a copy run from the code | Yes: [pc-files.md](pc-files.md) |
| The installed app, in `%LOCALAPPDATA%\Modelr` | Yes, Velopack's |
| `%TEMP%\Modelr.Tests` and `%TEMP%\Modelr` | No, left by tests and by the app |
| The results folder chosen in Settings, and the folders chosen for single modules | Yes, Matt's results. One chosen folder is inside a game's project: it has to be chosen again when that project moves |
| The mold kit's original folder, and the two mold folders beside it | Not by Modelr: everything needed is in `Molds`. Matt's to keep or delete |
| Visual Studio's C++ tools, CMake, the .NET 10 SDK, `gh`, `gitleaks`, `vpk`, and Docker for `actionlint` | Yes, to build, check and release |
| Blender, by `MODELR_BLENDER` | Only for the Game-ready tests that are skipped without it |
| The sibling apps named in [STANDARDS.md](../STANDARDS.md), and `~/.claude/stack` | To read only |
| The shared scratch folder beside the projects | None: nothing there is Modelr's |

## What a fresh clone wouldn't have

- `tools/`, ignored: the old script, kept only on Matt's computer to port from. It goes after the last module.
- The hook that scans for secrets before a commit. Turn it on with `git config core.hooksPath .githooks`.
- `bin`, `obj` and `TestResults`: nothing that matters. After the folder moves, delete `Molds/src/MoldKit/obj`: [dev/moldkit.md](dev/moldkit.md#building-it).
- Stashes: none. Files not committed: none but this handoff.
- Local branches: `playtest-keep-files`, at `bd586cf`. `main` has all of it, so it can be deleted.
