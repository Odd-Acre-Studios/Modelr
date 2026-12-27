# Modelr

A Windows app that runs AI tools on your Mac: pictures, sound, 3D models and video. An agent on the Mac does the work and
keeps the queue, so it carries on when the PC is off. Each tool is a separate module.

**Status:** early development. The app connects to the Mac, shows its health, keeps the agent up to date, and has modules for
pictures, sound, spoken lines and the voices for them, 3D models, game-ready models, video, and letting a game playtest itself.

## The app

Download `Modelr-win-Setup.exe` from the [newest release](https://github.com/Odd-Acre-Studios/Modelr/releases/latest). It
isn't signed, so Windows may ask before running it. It updates itself.

It opens on Settings. Enter your Mac's address and user name, and choose a name for it. Then **Create alias**, **Create key**
if the Mac still asks for a password, and **Test connection**. Those details stay on your PC.

## The agent on your Mac

For a Mac with an Apple chip. Use **Install agent** in the app, or in Terminal or over SSH, as yourself:

```bash
bash <(curl -fsSL https://github.com/Odd-Acre-Studios/Modelr/releases/latest/download/install.sh)
```

It shows what it will do and asks first. It needs your password once, to start the agent at boot. Then:

```bash
~/modelr/modelr status    # the version, the queue, and what is keeping it from updating, if anything
~/modelr/modelr health    # live gauges
~/modelr/modelr check     # look for a newer version now
~/modelr/modelr update    # install it
~/modelr/modelr help      # every command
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
