# Connecting the PC to the Mac

The app and `modelr` reach the agent through `ssh`. Nothing on the Mac is open to the network: the agent listens on the Mac's own
`127.0.0.1`, and ssh forwards one port on the PC to it.

**Code:** `Src/Modelr.Core/Connection` (the rules), `Src/Modelr.Platform/SshTunnel.cs` and `SshTools.cs` (running ssh),
`Src/Modelr.Client/AgentLink.cs` (the app's connection), `AgentConnection.cs` (one command's connection).

## Setting it up

Once, in the app, under **Settings**. The commands then use the same connection.

1. Enter the Mac's address, your short user name there, and a name for it here, such as `studio`.
2. **Create alias** shows what it will add to your SSH config, and adds it when you agree.
3. **Create key**, only if the Mac still asks for a password. Type the password in the window that opens. Modelr never sees it.
4. **Test connection**.
5. **Install agent**, if it isn't on the Mac yet: [agent/updates.md](agent/updates.md).
6. **Save and connect**.

What Create alias adds, at the end of the config and nowhere else, after making a backup:

```text
# >>> Modelr: made by the app, which replaces this section when you change it there
Host studio
    HostName 192.0.2.10
    Port 22
    User someone
    IdentityFile "D:/keys/modelr"
# <<< Modelr
```

If the name is already used elsewhere in the file, it says so and changes nothing.

## The settings

| Setting | Usual | Rule |
|---|---|---|
| Address | | An IP address or name |
| SSH port | 22 | 1 to 65535 |
| User | | Letters, digits, `.`, `_`, `-` |
| Name for it here | | The same. This is the ssh alias |
| SSH program | | Full path. Windows, Git and MSYS2 each have their own, with their own config |
| SSH config file | | Full path. Made if it isn't there |
| Key file | empty | Full path, or empty to let ssh choose |
| Agent port | 5280 | The agent's port on the Mac |

## What it runs

```text
ssh -N -T -F <config> -o BatchMode=yes -o ExitOnForwardFailure=yes -o ConnectTimeout=<10 or 30>
    -o ServerAliveInterval=5 -o ServerAliveCountMax=3 -L 127.0.0.1:<free port>:127.0.0.1:5280 studio
```

`BatchMode` means it never asks for anything. The `ServerAlive` options notice sleep and lost networks in about 15 seconds. Windows
ends this ssh when Modelr ends, even in a crash (`ProcessGroup`).

## When the Mac is busy

The Mac starts its ssh anew for each connection, so with every processor taken the first answer can take many seconds. ssh then says "timed out during
banner exchange", which only a Mac that is on can cause. One that is off fails with "connect to host ... timed out".

| | First try | Then |
|---|---|---|
| Busy | 10 seconds | A command says "The Mac is busy, still trying..." and tries twice more, for 30 seconds each. The app goes on trying |
| Off, or anything else | 10 seconds | A command says what to do and ends. The app goes on trying |

It is always safe: nothing is sent before the connection is there. If it is lost just as a job is queued, the job is **not** sent again, as the Mac
may have it: look with `modelr queue`.

**Measured** on an M1 Max (`ConnectPatience` has the times): 0.1 seconds idle, up to 5 beside two playtests in 0.21.0, and over 10 on that day's worst.
What keeps it short now: [agent/jobs.md](agent/jobs.md#leaving-the-mac-room).

## When it doesn't work

| It says | Do this |
|---|---|
| The Mac didn't answer | It is off, asleep, on another network, or the address is wrong |
| The Mac is on, but too busy to answer in time | Try again in a few minutes. The app shows what it is doing |
| The connection to the Mac isn't set up yet | Fill in Settings in the app. A copy run from the code has its own settings: [pc-files.md](pc-files.md) |
| That ssh program couldn't be started | Choose another under **SSH program, key and agent port** |
| The Mac is reachable, but the agent isn't answering | On the Mac: `~/modelr/modelr status`. Check the agent port |
| The Mac went quiet | It went to sleep or off the network. The app and a `make` that is waiting connect again by themselves |

The app tries again after 1 second, then less often, up to every 15 seconds.
