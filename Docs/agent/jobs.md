# How jobs run

One at a time, as all modules share one GPU and one pool of memory, except for those that [can share](#side-by-side).

**Code:** `Src/Modelr.Agent/Jobs/JobEngine.cs` (the queue), `RunningJob.cs`, `JobMeter.cs` (what a job uses), `Src/Modelr.Agent/Programs` (starting and stopping programs).

```text
queued -> running -> succeeded | failed | canceled | interrupted
      \-> canceled
```

## Before one starts

The next job waits while: the queue is paused, the Mac is too hot (this also pauses it), a program named in `waitForPrograms` is running, or an
update is about to go in. It looks again every 5 seconds. The reason is in `GET /status` and on the Queue page.

## Side by side

Each module's description says how its jobs get along with others, in `Sharing`:

| | Modules | At once |
|---|---|---|
| `MakesRoom` | Playtest | Up to two |
| `Beside` | Image, Sound, Voice, Voice design, Blender | One, next to those |
| `Alone` | Everything else, and every setup | Has the Mac to itself |

**Example:** two playtests, a video and a picture are queued in that order. Both playtests and the picture run at once. The video starts when all
three are done.

- **Order:** a short job may pass others to run beside a playtest. No playtest passes a job that has to run alone, or that would wait for hours.
- **Memory:** it starts only if as much is free as its `BesideNeedsBytes` says. Otherwise it waits, and the Queue page says so.
- **Processors:** a playtest plays fewer at a time while another needs them. The first one goes first, and the second takes what that leaves:
  [../modules/playtest.md](../modules/playtest.md#beside-other-jobs).
- **Heat:** the short job is stopped first, then the newest: [health.md](health.md#the-heat-rule).

### Leaving the Mac room

- **The first playtest counts as needing a processor for each game it runs**, however idle they look: games that wait for one look idle too.
- **Games give way** (`ProgramStart.GivesWay`): on a Mac they start through `taskpolicy -c utility`, so anything else gets a processor first. With
  every processor busy, ssh then answered in 0.4 seconds rather than 2.3, for 1% less work done. `nice` changed nothing.
- **A name is one job's** from when it asks for it until it ends, so two that finish together can't write the same file.

### What it costs

Every job keeps what it used: how many processors its own programs kept busy, how busy the graphics were, and the most memory in use. macOS doesn't say
whose work the graphics and memory were, so those two are the whole Mac's.

A module that calls `run.Did(...)` as it gets on, as Playtest does, is also timed: alone and while sharing. After a minute of each, the Queue page and
`modelr queue` say what it cost, such as "6% slower while sharing the Mac". The second of two playtests isn't timed this way: it is slow on purpose.

## While it runs

1. The values and files are checked again: something may have changed since it was queued.
2. If anything the module needs is missing, it fails and says to set it up.
3. For a module with `NeedsMemory`, Ollama's models are unloaded.
4. The module runs in an empty work folder, deleted afterwards.
5. Each file it keeps must really be inside the output folder, with links followed. Names are never reused: `fox.png`, `fox-2.png`.
6. If it kept nothing, it failed: "It finished, but made nothing."

A **setup** job does what is missing, in order, and checks each after. It refuses first if the disk hasn't room.

## Stopping one

Canceling tells the module, and ends every program it started, with everything those started. It has 30 seconds. If something won't stop, the queue pauses:
starting more beside it would be worse. The same happens for heat, with the job marked canceled and the reason kept.

## If the agent stops

What it was running becomes `interrupted` and is **not** run again by itself. Waiting jobs stay, and a paused queue stays paused.

## Things to know

- A job's id starts with the time, so ids sort by age.
- On Windows, where only tests run the agent, a program's children are found by parent number **and** start time. Windows reuses numbers.
- A line of output is cut at 2000 characters.
