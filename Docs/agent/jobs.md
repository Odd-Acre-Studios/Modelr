# How jobs run

One at a time: all modules share one GPU and one pool of memory.

**Code:** `Src/Modelr.Agent/Jobs/JobEngine.cs` (the queue), `RunningJob.cs`, `Src/Modelr.Agent/Programs` (starting and stopping programs).

```text
queued -> running -> succeeded | failed | canceled | interrupted
      \-> canceled
```

## Before one starts

The next job waits while: the queue is paused, the Mac is too hot (this also pauses it), a program named in `waitForPrograms` is running, or an
update is about to go in. It looks again every 5 seconds. The reason is in `GET /status` and on the Queue page.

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
running two jobs at once would be worse. The same happens for heat, with the job marked canceled and the reason kept.

## If the agent stops

The job it was running becomes `interrupted` and is **not** run again by itself. Waiting jobs stay, and a paused queue stays paused.

## Things to know

- A job's id starts with the time, so ids sort by age.
- On Windows, where only tests run the agent, a program's children are found by parent number **and** start time. Windows reuses numbers.
- A line of output is cut at 2000 characters.
