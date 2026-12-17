# Progress

**Now:** phase 2 is built and goes out as 0.1.0, to be installed on the real Mac.

| Phase | | Status |
|---|---|---|
| 1 | Agent and queue, with a fake module | Done, 2026-12-17 |
| 2 | Install and update on the Mac, real heat and health | Built, 2026-12-17 |
| 3 | The app and its connection | Next |
| 4 | Image, Sound, 3D model, Game-ready, Video | |
| 5 | Overnight runs | |

## Releasing

1. `Scripts/bump-version.sh`, commit, push. `release.yml` tests and publishes it in a few minutes.
2. On the Mac: `~/modelr/modelr update`.

To try the agent on the PC with fake modules instead: `Scripts/run-agent.sh`.

## To check on the real Mac

- Heat under a real load, and graphics use: GitHub's Macs are virtual, so they prove little about either.
- Unloading Ollama's models, with the first module that needs the memory.
- That the AI tools can use the graphics when started at boot with nobody signed in. With Image.

## Left for later

- Temperatures, fan speed and power on the gauges: macOS only gives these to an administrator through its own tool. Look for
  another way on the real Mac.
- Downloads, Homebrew, `uv` and pinned source code as ready-made requirements, and the Hugging Face token: with the first
  module that needs them.

## Decisions

- **2026-12-17:** modules are compiled into the agent and found by file name, so adding one changes no shared code.
- **2026-12-17:** if a module won't stop when its job is canceled, the queue pauses rather than risk running two jobs at once.
- **2026-12-17:** installing on the Mac comes before the app (Matt), so the app is built against the real agent.
- **2026-12-17:** releases are tested and built on Linux and don't wait for GitHub's Macs, which are in short supply (Matt).
- **2026-12-17:** the agent looks for updates every hour but installs one only when asked.
