# Looking after the agent

These work on the Mac and on the PC. On the Mac, type `~/modelr/modelr`; there are no others there.

| Command | Does |
|---|---|
| `modelr status` | Versions, the queue, the last failure |
| `modelr health` | Live gauges. Ctrl+C stops them |
| `modelr check` | Looks for a newer agent now. It also looks every hour |
| `modelr update` | Installs it, and stays until the new version has proved itself |
| `modelr version` | The installed version, even if the agent isn't running |

```text
$ modelr status
Version   1.0.0
Newest    1.1.0, ready to install
Checked   2 h ago
Queue     running, 2 waiting
Running   image, 40%
Failed    video, last: It ran out of memory.
```

```text
$ modelr health
Heat      0, normal (jobs stop at 2)
Processor [#############.................] 42%
Memory    [###################...........] 41.0 GB of 64.0 GB used, running short
```

```text
$ modelr update
downloading 1.1.0
1.1.0 is downloaded and waiting. A job is running.
restarting into 1.1.0
Updated from 1.0.0 to 1.1.0.
```

`Holdup`, when `status` shows it, is what keeps it from updating. If a new version doesn't work, the Mac goes back by itself, and
`update` says so: [../agent/updates.md](../agent/updates.md).

## When it isn't answering

`modelr status` on the Mac then says where its logs are, inside `~/modelr`:

- `data/logs/agent.log`: the agent's own log
- `data/logs/start.log`: anything from before it started, and going back from a bad version

The port is in `~/modelr/port`. `--port` or `MODELR_PORT` asks at another.
