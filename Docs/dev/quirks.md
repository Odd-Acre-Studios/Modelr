# Quirks

Things that went wrong in ways nobody would guess. Search here before calling something flaky.

## Races found so far

Each looked like a flaky test and was real.

| Seen | Cause | Held by |
|---|---|---|
| A new result went off the list (0.15.1) | An older answer arrived after a newer one | `AnOlderListOfFilesNeverTakesAwayANewerResult` |
| GitHub's Windows machine froze in 6 of 10 runs (0.16.0) | Windows reuses process numbers, so the agent ended programs that weren't its own | `ProcessTableTests` |
| "Couldn't be saved" was gone in seconds (0.16.1) | Each refresh cleared the message | `ResultMessageTests` |
| A quick result could go to the wrong folder (0.17.0) | Another program saw it before its folder was recorded | `AResultIsNotSavedWhileAnotherProgramIsStillSayingWhereItGoes` |
| 0.18.0's first two release runs: a job's leftover program kept running | On a busy machine no look fell between its start and its parent's end. On Windows there is now one more look at the end; on a Mac it can't be traced back | `OnWindowsAProgramStartedJustBeforeItsParentEndedIsStoppedToo` |
| 0.19.0's CI: "Cannot create a file when that file already exists" | Of two results with one name, one took a name the other was just finishing. That save failed; nothing was overwritten | `AResultBothSaveIsFetchedOnceAndTwoOfOneNameAreBothKept`, now and then |

Two were only the tests, up to 0.19.0: `OnWindowsAProgramStartedJustBeforeItsParentEndedIsStoppedToo` and `AProgramLeftBehindByAFinishedJobIsStopped`
failed when the program was already stopped by the time they looked for it.

Not explained: 0.15.0's first release run, "Waited too long until it connects"; and `ModelFilesAreCheckedAndADamagedOneIsNeverKept`, once on Linux on
2026-12-26, before `LocalSite`. Before 0.21.0, `FinishedJobsAreClearedFromTheQueueOneByOneOrAll` failed now and then: it now waits for its row to be
drawn, but once, "the history is empty" ran out too, and nobody saw why.

**A failing processor** looks just like a flaky test. In 0.21.0 a fake game "crashed (it ended with -1073741819)", an access violation in a program with
nothing but .NET in it. Windows' event log (Application, source "Application Error") tells them apart: a bug crashes in one place, a bad processor all
over .NET itself. Believe GitHub's runs then.

## Tools

- **Spectre.Console** adds color on GitHub even into a file. `CommandLine.Screen` turns it off. It broke 0.16.0's first release.
- **Avalonia.Headless.XUnit** breaks on xunit.v3 4, so `UiHarness` runs the session itself.
- **Blender** crashes now and then in OpenVDB while rebuilding a surface. Game-ready tries once more.
- **ffmpeg** finds no loudness in under 0.4 seconds of sound, so a grunt is measured several times in a row.
- **mlx-audio** downloads Chatterbox's tokenizer by itself while loading. It is downloaded first, pinned, and downloads are then off.
- **macOS** can take 10 seconds to start the agent again.

## Reading the logs

- "The window was busy for N s", in the app's log: it froze. Where the logs are: [../pc-files.md](../pc-files.md), [../agent/storage.md](../agent/storage.md).
- Every workflow job has a time limit, since a release once hung in its tests.
