# Game playtest

Runs a game that can play itself, many times, and reports what happened.

**Code:** `Src/Modules/Modelr.Modules.Playtest`: `PlaytestModule.cs` (the batch), `GameRun.cs` (one run), `GameBuild.cs` (the zip),
`KeptFiles.cs` (files a game keeps), `Contract.cs` (the files shared with a game).

| Option | Takes | Usually |
|---|---|---|
| `--build` | A zip of the game's playtest build | Needed |
| `--name` | File name | The build's, with `-report` |
| `--scenario` | What to test, in the game's own words | None |
| `--runs` | 1 to 10000 | 8 |
| `--minutes` | Longest run, in minutes of the game, 0.1 to 600 | 10 |
| `--copies` | How many at once, up to 64. 0 lets the Mac decide | 0 |
| `--seed` | The first seed, 0 to 1000000000. Each run uses the next | 1 |

```bash
modelr make playtest --build D:\Games\Builds\mygame-playtest.zip --scenario "land=1 level=20" --runs 200
modelr make playtest --build mygame-playtest.zip --runs 1 --seed 57     # play one run again
```

It makes an `.html` report, and a `.zip` with `results.json` and the last output of each run that failed. Files the game
[kept](#files-a-game-keeps) are in the `.zip` too.

## What it does

1. Plays one short run twice. If the game doesn't work, that shows in seconds. If both end the same, a seed can be repeated.
2. Plays the rest, several at once: by itself, all but two processors, with 2 GB of memory for each.
3. At heat 1 it plays half as many at a time, and above that one.
4. Gives up when the first 5 all fail. Stops a run that gets no further for 3 minutes.
5. Saves a report of what was finished, even when canceled or stopped for heat.

It uses no AI model and needs nothing installed.

## Beside other jobs

A picture, a sound, a voice or a Blender job can run at the same time, and so can a second playtest: [../agent/jobs.md](../agent/jobs.md#side-by-side).

- **A short job** mostly fits in the two processors that are always left free. If it uses more, fewer runs are played at a time until it is done.
- **Of two playtests**, the first goes on at full speed. The second uses only what the first leaves, and always plays at least one. Sharing evenly would
  finish the first later, and the second no sooner. It helps when the first has few runs, is at its last ones.

Games also give way to everything else on the Mac: [../agent/jobs.md](../agent/jobs.md#leaving-the-mac-room).

A run that has started is never stopped to make room: it takes effect as runs end. The Queue page says how much slower a playtest was while sharing.

## Making a game work with it

**Read [playtest-speed.md](playtest-speed.md) too**, before you write the game's side: how to make runs several times faster, and still the same.

Put `playtest.json` at the top of the zip:

```json
{ "contract": 1, "name": "My Game", "version": "0.3.1", "platform": "macos-arm64", "program": "MyGame.app/Contents/MacOS/MyGame" }
```

The program is started like this:

```text
MyGame -batchmode -nographics -logFile - -playtest <plan.json> -playtest-out <folder>
```

It reads the plan:

```json
{ "contract": 1, "seed": 57, "minutes": 10, "scenario": "land=1 level=20" }
```

As it plays, it prints how far it is, or why it can't:

```text
[playtest] progress 42
[playtest] failed: there is no land 9
```

At the end it writes `result.json` into the folder and ends with 0:

```json
{
  "outcome": "Reached level 21",
  "errors": [],
  "fingerprint": "9f2c1a",
  "numbers": [{ "name": "Gold", "value": 1250 }, { "name": "Deaths", "value": 2 }]
}
```

`fingerprint` is the same for two runs that went exactly the same way. Exit code 3 means the game refused; any other but 0 counts as a
crash. Nothing about one game belongs in the module.

## Heroes and rules for the Fight lab

A build can also hold `lab.json` and a small program with the game's own rules. The app's Fight lab then lets a person put a hero
together and sends the fights here. The module itself takes no notice of them: [../app/fight-lab.md](../app/fight-lab.md).

## Files a game keeps

The folder of a run is deleted when it ends. A game that wants to keep files, such as its own logs, puts them in a folder named
`keep` inside it, next to `result.json`. They go into the `.zip` in a folder for each seed:

```text
results.json
seed-57.log
seed-57/fights/a.tsv.gz
```

- **Whichever way a run ends**, its files are kept: with a result, crashed, refused, frozen, or cut off because the job was stopped.
  Write them as you go. The short runs that try the game out keep nothing.
- **Limits:** 500 MB for one run and 2 GB for all of them, before packing. A small file counts as 4 KB. A run whose files don't fit
  keeps none of them, and the runs after it still can. The same goes when less than 1 GB of the disk would be left.
- **When a job is stopped**, runs are packed for 5 more seconds.
- **Links** aren't followed. Characters that Windows doesn't allow in a name become `_`.
- **Kept files never fail a run or a job.** If the disk fails while packing, the results are saved without them.

What was kept and left out is in the job's output, in the report, and in `results.json`, only when a game kept something:

```json
"keptFiles": { "runs": 1, "files": 1, "bytes": 5120, "cutOff": [], "leftOut": [{ "seed": 58, "why": "Its files came to more than ..." }] }
```

`cutOff` has the seeds that were still being played when the job was stopped. They aren't in `runs`.
