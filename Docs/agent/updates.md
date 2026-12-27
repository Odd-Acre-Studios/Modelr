# Installing and updating the agent

**Code:** `Deploy/install.sh`, `Deploy/start.sh`, `Deploy/modelr`, `Src/Modelr.Agent/Updates`. **Test:** `Tests/install-test.sh`, on GitHub's Macs only.

## Installing

**Install agent** in the app, or on the Mac, as yourself and not with sudo:

```bash
bash <(curl -fsSL https://github.com/Odd-Acre-Studios/Modelr/releases/latest/download/install.sh)
```

It shows what it will do and asks. It needs your password once, to start the agent at boot. Running it again repairs it. With `uninstall` at the end it
removes the program and keeps `data`.

| Variable | Changes |
|---|---|
| `MODELR_HOME` | The folder, usually `~/modelr` |
| `MODELR_PORT` | The port, usually 5280 |

## What is in ~/modelr

| | |
|---|---|
| `versions/1.2.0/` | Each version whole: agent, modules, `modelr-cli` |
| `current`, `previous` | Version numbers |
| `trying` | There while a new version is on trial |
| `failed` | The last one that didn't work |
| `port` | |
| `start.sh`, `modelr` | What macOS starts, and what you type |
| `data/` | [storage.md](storage.md) |

## Updating

It looks every hour, and installs only when asked: **Update** in the app, or `modelr update`.

1. Download it, check its checksum, and run it once to see that it starts on this Mac.
2. Wait for the running job.
3. Change `current`, write `trying`, and end with code 75.
4. `start.sh` starts the new version. After 5 good seconds it deletes `trying`, and has proved itself.
5. If that doesn't happen within 60 seconds, `start.sh` goes back to `previous` and writes `failed`.

`start.sh` and `modelr` are replaced only after step 4. Keep `start.sh` small: it is what rescues everything else, and it runs on macOS's own bash 3.2.

## Starting it by hand

```text
modelr-agent --data <folder> [--port <number>] [--install <folder>] [--modules <extra folder>]...
```

Without `--install` it never updates itself, and also logs to the screen.
