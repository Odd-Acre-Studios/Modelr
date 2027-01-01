# Commands

`modelr` does from a terminal what the app does, with the same connection, settings and results. The program is `modelr-cli`;
`modelr` is what you type.

**On the PC** it comes with the app. Open the app once after installing, then open a **new** terminal.
**On the Mac** it only looks after the agent: [mac.md](mac.md).

## All of them, on the PC

| Command | Does | More |
|---|---|---|
| `modelr modules` | What can be made, and whether it is set up | [make.md](make.md) |
| `modelr make <module>` | Makes something, shows how it goes, saves it here | [make.md](make.md) |
| `modelr make <module> --help` | That module's options | [make.md](make.md) |
| `modelr setup <module>` | Installs what it needs on the Mac | [make.md](make.md#setting-a-module-up) |
| `modelr queue` | What runs, what waits, the last 10 finished | [queue-and-results.md](queue-and-results.md) |
| `modelr pause` | Pauses the queue; a running job goes on | [queue-and-results.md](queue-and-results.md) |
| `modelr resume` | Lets it go on | [queue-and-results.md](queue-and-results.md) |
| `modelr cancel <job>` | Cancels a job, by its six characters from `queue` | [queue-and-results.md](queue-and-results.md) |
| `modelr output <job>` | What a job's program said, such as why it failed | [queue-and-results.md](queue-and-results.md) |
| `modelr results` | Everything made, and where it is | [queue-and-results.md](queue-and-results.md#results) |
| `modelr save` | Saves the results that aren't on this PC yet | [queue-and-results.md](queue-and-results.md#results) |
| `modelr status` | The agent's version, the queue, what holds up an update | [mac.md](mac.md) |
| `modelr health` | Live gauges of the Mac; Ctrl+C to stop | [mac.md](mac.md) |
| `modelr check` | Looks for a newer agent now | [mac.md](mac.md) |
| `modelr update` | Updates the agent on the Mac. The app updates itself | [mac.md](mac.md) |
| `modelr version` | This program's version. Needs no Mac | |
| `modelr help` | The list | |

`--port <number>` on any of them asks an agent on this computer instead: [../dev/testing.md](../dev/testing.md#trying-it-by-hand).

Only in the app: the Fight lab, the prints, setting up the connection, the download limit, the Hugging Face token, deleting files, and moving or clearing jobs.

## How it ends

| Code | Means |
|---|---|
| 0 | It worked |
| 1 | It didn't, and said why |
| 2 | It was typed wrong; nothing was done |
| 130 | You stopped it with Ctrl+C |

Using these in a script: [scripting.md](scripting.md).
