# Game playtest

Runs a game that can play itself, many times, and reports what happened.

**Code:** `Src/Modules/Modelr.Modules.Playtest`: `PlaytestModule.cs` (the batch), `GameRun.cs` (one run), `GameBuild.cs` (the zip),
`Contract.cs` (the files shared with a game).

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

It makes an `.html` report, and a `.zip` with `results.json` and the last output of each run that failed.

## What it does

1. Plays one short run twice. If the game doesn't work, that shows in seconds. If both end the same, a seed can be repeated.
2. Plays the rest, several at once: by itself, all but two processors, with 2 GB of memory for each.
3. At heat 1 it plays half as many at a time, and above that one.
4. Gives up when the first 5 all fail. Stops a run that gets no further for 3 minutes.
5. Saves a report of what was finished, even when canceled or stopped for heat.

It uses no AI model and needs nothing installed.

## Making a game work with it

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
