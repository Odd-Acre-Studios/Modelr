# Progress

What is going on now. How things work is in [Docs](Docs/README.md), and why in [Docs/dev/decisions.md](Docs/dev/decisions.md).

**Newest release:** 0.21.0, 2026-12-29: jobs side by side, [Docs/agent/jobs.md](Docs/agent/jobs.md#side-by-side).

**Now:** 0.21.1, a busy Mac no longer makes commands fail: [Docs/connection.md](Docs/connection.md#when-the-mac-is-busy). Two playtests kept every
processor busy, and ssh waited behind them. Measured on the Mac before the fix; to measure again after the release.

**Next, if Matt wants it:** taking turns, so a quick playtest can cut into a long one that then goes on where it was.

## Waiting on Matt

- Trying `modelr` on the PC, over ssh to the real Mac and from the installed app's PATH: neither has been tried yet.
- Which of the things only the app does should be commands too: [Docs/cli/README.md](Docs/cli/README.md) lists them.
- Making 100+ models in one go. Prompts already batch; pictures don't, as each job takes one file. Choose many files at once, or
  chained steps (prompts to pictures to 3D models to game-ready)? `modelr` in a script does the second now:
  [Docs/cli/scripting.md](Docs/cli/scripting.md). Ask what the models are made from before building.

## To check on the real Mac

- Whether the agent comes back after the Mac restarts.
- Heat under a real load, and Playtest playing fewer at a time when it gets warm.
- Unloading Ollama's models before a module that needs the memory.
- Voice design, and one of its voices in Voice lines; both of Voice's AI models: how they sound, how long a line takes, the effects.
- The Blender module: setting it up, a script with MPFB, and Eevee and Cycles when the agent, not a person, starts Blender.
- Side by side: how much slower a playtest really gets next to Image, Sound, Voice and Blender, and whether the Mac stays cool. The
  memory each needs (`BesideNeedsBytes`) is a careful guess; put the measured numbers in.
- Video, and the first FBX through Game-ready with Blender 5.3. On the PC, 5.3.1 now crashes in most tries while rebuilding the
  surface (2026-12-29); if it does on the Mac too, trying twice isn't enough.
- Whether the window still freezes in a long run (the log says), and whether the progress bars match real jobs.

Image, 3D model, Game-ready, Sound and Playtest work there.

## Phases

| Phase | | Status |
|---|---|---|
| 1 | Agent and queue, with a fake module | Done, 2026-12-17 |
| 2 | Install and update on the Mac, real heat and health | Done, 2026-12-17 |
| 3 | The app and its connection | Done, 2026-12-17 |
| 4 | Image, Sound, 3D model, Game-ready, Video | Done, in daily use from 2026-12-20. Video not tried there yet |
| 5 | Overnight runs | Not started: making many at once comes first |

## Left for later

- "Send to Unity", from the brief.
- Temperatures, fan speed and power on the gauges: macOS gives these only to an administrator. Look for another way.
- An undo for results removed from the list, if Matt asks.
- Secrets in Windows Credential Manager: nothing secret is kept on the PC yet.
