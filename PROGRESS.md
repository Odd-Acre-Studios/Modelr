# Progress

**Now:** 0.4.0 adds Sound. Next: 3D model, Game-ready, Video. The design session comes once they are in, so there is real
content to design around (Matt, 2026-12-17: it looks like a mainframe; it should feel like an app for a creative process).

| Phase | | Status |
|---|---|---|
| 1 | Agent and queue, with a fake module | Done, 2026-12-17 |
| 2 | Install and update on the Mac, real heat and health | Done, 2026-12-17 (0.1.0 on the real Mac) |
| 3 | The app and its connection | Done, 2026-12-17 (0.2.0, 0.3.0). Design still to do |
| 4 | Image, Sound, 3D model, Game-ready, Video | Image and Sound built, not yet tried on the real Mac |
| 5 | Overnight runs | |

## Releasing

1. `Scripts/bump-version.sh`, commit, push. `release.yml` tests and publishes it in a few minutes.
2. The app updates itself. Then Settings > Update for the agent, or `~/modelr/modelr update` on the Mac.

To try the agent on the PC with fake modules instead: `Scripts/run-agent.sh`.

## To check on the real Mac

- Whether the agent comes back after the Mac restarts (installed 0.1.0 on 2026-12-17, not restarted yet).
- Heat under a real load, and graphics use: GitHub's Macs are virtual, so they prove little about either.
- Unloading Ollama's models, with the first module that needs the memory.
- That the AI tools can use the graphics when started at boot with nobody signed in: the first picture shows it.
- Image downloads its 15 GB model on the first picture, not during setup, as the old script did.

## How modules pin what they install

- Source code at an exact commit, Python packages from a lock file with hashes, model files by revision with checksums.
- Sound's packages are locked as they were on the day of its pinned commit (2026-11-25), so they match what the old script ran.
  Its model is Stability AI's, under their community license.

## Left for later

- Temperatures, fan speed and power on the gauges: macOS only gives these to an administrator through its own tool. Look for
  another way on the real Mac.
- Downloads, Homebrew, `uv` and pinned source code as ready-made requirements, and the Hugging Face token: with the first
  module that needs them.

- Secrets in Windows Credential Manager: nothing secret is kept on the PC yet. With the Hugging Face token.

## Decisions

- **2026-12-17:** the app only writes its own marked section at the end of the SSH config, after showing it, with a backup.
- **2026-12-17:** passwords are only ever typed into ssh's own window, never into the app.

- **2026-12-17:** modules are compiled into the agent and found by file name, so adding one changes no shared code.
- **2026-12-17:** if a module won't stop when its job is canceled, the queue pauses rather than risk running two jobs at once.
- **2026-12-17:** installing on the Mac comes before the app (Matt), so the app is built against the real agent.
- **2026-12-17:** releases are tested and built on Linux and don't wait for GitHub's Macs, which are in short supply (Matt).
- **2026-12-17:** the agent looks for updates every hour but installs one only when asked.
