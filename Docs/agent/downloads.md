# The download speed limit

One limit for everything the agent downloads at once: 800 megabits a second, unless changed in the app under Settings. 0 is none. A change applies at
once, to downloads already going too.

**Code:** `Src/Modelr.Kit/Bandwidth.cs` (the limit), `Download.cs`, `Src/Modelr.Agent/Network/LimitedProxy.cs`.

There are two ways through it:

- **The agent's own downloads** use `Download`, which waits its turn in `Bandwidth`. It checks the file, and carries on a download that stopped.
- **Programs it starts** (Homebrew, git, uv, a tool's own downloads) are pointed at a relay in the agent with `HTTPS_PROXY`. It passes encrypted web
  connections along, slowed. It can't read them, and listens on the Mac only.

So a module gets this for free if it uses `Download` or `run.RunProgramAsync`. Never use `HttpClient` or `Process` in one.

**Tests:** `BandwidthTests` in `Tests/Modelr.Agent.Tests`. Tried with real curl and git: 1.99 MB/s against a limit of 2.
