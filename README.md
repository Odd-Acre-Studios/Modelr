# Modelr

A Windows app that runs AI tools on your Mac: pictures, sound, 3D models and video. An agent on the Mac does the work and
keeps the queue, so it carries on when the PC is off. Each tool is a separate module.

**Status:** early development. The agent installs and updates itself, but has no AI tools yet, and there is no app yet.

## The agent on your Mac

For a Mac with an Apple chip. In Terminal, or over SSH, as yourself:

```bash
bash <(curl -fsSL https://github.com/Odd-Acre-Studios/Modelr/releases/latest/download/install.sh)
```

It shows what it will do and asks first. It needs your password once, to start the agent at boot. Then:

```bash
~/modelr/modelr status    # the version, the queue, and what is keeping it from updating, if anything
~/modelr/modelr health    # live gauges
~/modelr/modelr check     # look for a newer version now
~/modelr/modelr update    # install it
```

## Build

Needs the .NET 10 SDK.

```bash
dotnet test --solution Modelr.slnx
./Scripts/run-agent.sh          # the agent on this computer, with a fake module to try it
```

[BRIEF.md](BRIEF.md) says what it does, [STANDARDS.md](STANDARDS.md) how it's built, [PROGRESS.md](PROGRESS.md) where it's up
to.

MIT License. Copyright (c) 2026 Odd Acre Studios.
