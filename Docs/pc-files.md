# Files and settings on the PC

**Code:** `Src/Modelr.Client/AppPaths.cs`, `Preferences.cs`, `ResultFiles.cs`, `Src/Modelr.Core/Settings/AppSettings.cs`.

Everything is in `%APPDATA%\Modelr\App`. A copy run from the code uses `%APPDATA%\Modelr\Dev`, so trying something never touches
the real settings. The app and `modelr` share these files.

| File | Holds |
|---|---|
| `settings.json` | The settings below |
| `results.json` | Which results were saved here and where, which were removed, and where each job's results go |
| `prints/` | The Prints page's: the list (`prints.json`) and a copy of each file, in a folder of its own under `files/`: [app/prints.md](app/prints.md) |
| `lab/` | The Fight lab's: what is filled in and the heroes kept (`lab.json`), the last run (`run.json`), its results (`results/`), and the open build's rules program |
| `logs/modelr.log` | The app's log |
| `logs/modelr-cli.log` | The commands' log |

A log starts again at 5 MB; the one before is kept as `modelr.1.log`. The Mac's address, user and alias are hidden in both.

`%LOCALAPPDATA%\Modelr` is the program itself. The updater owns it and replaces it: never keep anything there.

## settings.json

| Setting | Holds | Changed by |
|---|---|---|
| `connection` | How to reach the Mac: [connection.md](connection.md) | Settings page |
| `resultsFolder` | Where results go. Empty: they stay on the Mac | Results page |
| `saveTo` | The folder last used for each module, by module id | Make page. Not by `--save-to` |
| `models` | The AI model last chosen for each module, by module id | Make page. Not by `--ai-model` |
| `startWithWindows` | | Settings page |
| `window` | Where the window was | The window |

```json
{
  "resultsFolder": "D:\\Games\\Art",
  "saveTo": { "voice": "D:\\Games\\Art\\Voices" },
  "models": { "voice": "chatterbox-v3" }
}
```

A file that can't be read is set aside as `settings.json.unreadable`, and the defaults are used.

## Two programs at once

The app and a command can both be open. So **never write these files directly**:

- Settings change through `Preferences.Change(s => s with { ... })`. It takes a lock and starts from what is saved now.
- Results are recorded through `ResultFiles`, which does the same. A lock for each result stops both downloading it.
- While jobs are being queued, `ResultFiles.QueuingAsync` is held until it is recorded where their results go. Otherwise the
  other program could save a quick result in the wrong folder.

A new setting must also be added to `AppSettings.Equals`, or changing only that one saves nothing.
