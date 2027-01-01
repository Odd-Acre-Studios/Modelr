# Decisions

Why some things are as they are. Those marked Matt were theirs to make: ask before changing them.

| Date | Decision |
|---|---|
| 2026-12-17 | The app writes only its own marked section of the SSH config, after showing it, with a backup |
| 2026-12-17 | Passwords are typed only into ssh's own window |
| 2026-12-17 | Modules are found by file name, so adding one changes no shared code |
| 2026-12-17 | A module that won't stop pauses the queue, rather than risk two jobs at once |
| 2026-12-17 | Releases don't wait for GitHub's Macs, which are scarce (Matt) |
| 2026-12-17 | The agent looks for updates every hour, but installs only when asked |
| 2026-12-17 | An agent that doesn't know a request gives a message, never a crash (Matt) |
| 2026-12-17 | One download limit for everything, set in the app: the Mac is first behind the firewall (Matt) |
| 2026-12-17 | The window always comes back where it was. Not a setting (Matt). Saved as it changes since 0.21.2, as an update ends the app without closing its window |
| 2026-12-17 | The look, Darkroom, with blue (Matt) |
| 2026-12-20 | The window must never freeze while the Mac works (Matt) |
| 2026-12-20 | Game-ready gives back the type it was given, textures inside (Matt) |
| 2026-12-26 | The app and the commands share one library with no screen code. Neither has logic of its own (Matt) |
| 2026-12-26 | The commands are `modelr-cli`, typed as `modelr`. The plain name is kept for a window, on the Mac too (Matt) |
| 2026-12-26 | Commands use Spectre.Console (Matt) |
| 2026-12-27 | `--ai-model`, as Game-ready has an input called `model` |
| 2026-12-27 | `--save-to` and `--ai-model` don't change what the app's form remembers |
| 2026-12-28 | The Fight lab is a page here, not a program of its own. It takes the rules from the game's build and knows no game itself, so the two can't drift apart (Matt) |
| 2026-12-29 | The Blender module runs any script it is sent: nothing else is on that Mac (Matt). Its add-ons are in a Blender home of their own |
| 2026-12-29 | Two playtests and one short job may run at once: nearly all that runs is playtests (Matt). The first playtest goes first, as sharing evenly helps neither |
| 2026-12-31 | Modelr keeps track of 3D prints too, on the PC and without the Mac. Bambu Studio still slices and prints (Matt) |
| 2027-01-01 | Molds: only the idea of the sliding pieces is from elsewhere. Every size is our own, measured against the mold that gave the idea (Matt) |
| 2027-01-01 | No compiled library in the repo: Manifold is kept as source and built with the rest (Matt) |
| 2027-01-01 | A release waits for the secret scan and every test, in one workflow. 0.19.0 shipped although its tests had failed (Matt) |
