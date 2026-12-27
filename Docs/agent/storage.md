# What the agent keeps

**Code:** `Src/Modelr.Agent/Storage`. All of it is in `~/modelr/data`:

| Path | Holds |
|---|---|
| `output/` | Results |
| `inputs/` | Files sent from the PC |
| `tools/` | Everything modules installed |
| `work/` | A folder for the running job |
| `secrets/` | One file each, readable only by its user |
| `logs/agent.log`, `logs/start.log` | |

Beside them are the settings file and the SQLite database of jobs, their output, files, and whether the queue is paused.

## Settings

`GET /settings`, `PUT /settings`. One out of range is put back to something that works.

| Setting | Usual | Means | In the app |
|---|---|---|---|
| `heatLimit` | 2 | Level at which a job is stopped, 1 to 4 | No |
| `waitForPrograms` | none | Start nothing while a program whose command line has one of these runs | No |
| `downloadLimitMbps` | 800 | For all downloads together. 0 is no limit | Yes |
| `earlierInstall` | `ai-studio` | The old script's folder, from the home folder | No |
| `ollamaPort` | 11434 | | No |

For those not in the app, on the Mac. `PUT` replaces all of them, so start from what is there:

```bash
curl -s http://127.0.0.1:5280/settings > settings.json     # change it, then:
curl -s -X PUT http://127.0.0.1:5280/settings -H 'Content-Type: application/json' -d @settings.json
```

## Secrets

Only `huggingface` now: a token for AI models that need an account. It can be saved and removed, never read back, and is never logged or put on a
command line. Save it in the app, under Settings.

## Changing the database

Each change is one more entry in the list in `JobStore.cs`, and **only adds**: a new table, or a column that can be empty. After a failed update
the version before runs on the same file.

## Things to know

- A result keeps its module and prompt itself, so it outlives its job.
- Files are deleted only from Modelr's own folders. A result swapped for a link elsewhere is forgotten, not followed.
