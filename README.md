# Modelr

A Windows app that runs AI tools on your Mac: pictures, sound, 3D models and video. An agent on the Mac does the work and
keeps the queue, so it carries on when the PC is off. Each tool is a separate module.

**Status:** early development. The agent and its queue work; there is no app to install yet.

## Build

Needs the .NET 10 SDK.

```bash
dotnet test --solution Modelr.slnx
./Scripts/run-agent.sh          # the agent on this computer, with a fake module to try it
```

[BRIEF.md](BRIEF.md) says what it does, [STANDARDS.md](STANDARDS.md) how it's built, [PROGRESS.md](PROGRESS.md) where it's up
to.

MIT License. Copyright (c) 2026 Odd Acre Studios.
