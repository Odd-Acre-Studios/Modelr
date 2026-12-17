# Progress

**Now:** phase 1 is built and waiting for Matt to try it.

| Phase | | Status |
|---|---|---|
| 1 | Agent and queue, with a fake module | Built, 2026-12-17 |
| 2 | The app and its connection | Next |
| 3 | Onto the Mac, with Image | |
| 4 | Sound, 3D model, Game-ready, Video | |
| 5 | Overnight runs | |

## Trying phase 1

In Git Bash, from this folder: `./Scripts/run-agent.sh`. In a second one:

```bash
a=http://127.0.0.1:5280
curl $a/modules                  # two work, two are broken on purpose
curl -N $a/events                # live updates; leave it open in a third window
curl $a/jobs -H "Content-Type: application/json" \
  -d '{"module":"fake","times":3,"values":{"prompt":"a \"red\" fox for $5","name":"fox"}}'
curl $a/jobs
```

Results are in `artifacts/agent/output`. Give `"do":"sleep"` as a value for a job that runs two minutes, then cancel it with
`curl -X POST $a/jobs/<id>/cancel`, or stop the agent and start it again to see the job marked interrupted.

## Left for later phases

- Downloads, Homebrew, `uv` and pinned source code as ready-made requirements, and the Hugging Face token: phase 3, with the
  first module that needs them.
- Live health gauges (Matt, 2026-12-17): agent readings and the app's Health screen in phase 2, checked on the Mac in phase 3.
- Heat: the agent stops a job and pauses the queue, as the old script did, but doesn't yet log each change or keep a job's
  highest level, which the script showed. Phase 2.
- Heat and Ollama are tested with fakes only. The real ones get checked on the Mac in phase 3.

## Decisions

- **2026-12-17:** modules are compiled into the agent and found by file name, so adding one changes no shared code.
- **2026-12-17:** if a module won't stop when its job is canceled, the queue pauses rather than risk running two jobs at once.
- **2026-12-17:** the fake modules live under `Tests/` and are never part of the real agent.
