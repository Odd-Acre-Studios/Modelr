# The agent's API

JSON over HTTP on the Mac's `127.0.0.1:5280`. There is no login: only programs on the Mac, or through the ssh connection, can reach it.
Requests with an `Origin` header, or a `Host` other than `localhost` or `127.0.0.1`, get 403, so no web page can use it.

**Code:** `Src/Modelr.Agent/AgentApi.cs`; the types are in `Src/Modelr.Core/Api/ApiTypes.cs`. From C#, use `AgentClient`.
**Tests:** `Tests/Modelr.Agent.Tests`.

| Call | Does |
|---|---|
| `GET /status` | Version and update, queue, heat, free disk, Ollama's loaded models |
| `GET /health` | The gauges for the last 10 minutes. Asking makes it read more often |
| `GET /update` | The version, and what is happening with an update |
| `POST /update/check` | Looks for a newer one now, and waits for the answer |
| `POST /update` | Installs it. Answers at once; follow it with `GET /update` |
| `GET /modules` | Every module: description, state, what is missing, for each AI model too |
| `GET /modules/{id}/setup` | What setting it up would do |
| `GET /jobs` | Running, waiting, and the newest 200 finished |
| `POST /jobs` | Queues a run or a setup |
| `GET /jobs/{id}` | One job, with the end of its output |
| `POST /jobs/{id}/cancel` | Cancels it |
| `POST /jobs/{id}/move` | Moves it in the queue: `{"to": 0}` is first |
| `DELETE /jobs/{id}` | Takes a finished one off the history. Its results stay |
| `POST /jobs/clear` | The same for all finished ones |
| `POST /queue/pause`, `POST /queue/resume` | |
| `GET /events` | Live updates, as server-sent events |
| `GET /files` | Every file: results, and those sent from the PC |
| `POST /files?name=fox.png` | Sends one; the body is the file, up to 2 GB |
| `GET /files/{id}` | Fetches one. Ranges work |
| `DELETE /files/{id}` | Deletes one, unless an unfinished job needs it |
| `GET /settings`, `PUT /settings` | [storage.md](storage.md#settings) |
| `GET /secrets` | Which are saved, by name. No call returns one |
| `PUT /secrets/{name}`, `DELETE /secrets/{name}` | Saves or removes one |

## Examples

On the Mac, or with `./Scripts/run-agent.sh` on the PC:

```bash
curl -s http://127.0.0.1:5280/modules
curl -s http://127.0.0.1:5280/jobs -H 'Content-Type: application/json' \
     -d '{"module": "image", "values": {"prompt": "a red fox", "name": "fox"}, "times": 2}'
curl -s http://127.0.0.1:5280/jobs -H 'Content-Type: application/json' \
     -d '{"kind": "setup", "module": "voice", "model": "chatterbox-v3"}'
curl -s --data-binary @fox.png 'http://127.0.0.1:5280/files?name=fox.png'     # gives its id
```

Queuing gives a list with one job for each time:

```json
[{ "job": { "id": "01a2b634a3aa75c2b4cfac17e50bdaf7", "kind": "run", "module": "image", "state": "queued" }, "results": [] }]
```

A file input takes a file's **id**, never a path. No path on the Mac is ever sent.

## When it says no

```json
{ "message": "Some of the values can't be used.", "fields": { "name": "Use up to 80 letters, digits, - and _." } }
```

400: something in the request is wrong. 404: there is no such thing, or the agent is too old to know the call. 409: not possible as things are now.

## Changing it

The app and the agent update separately, so a new app can meet an old agent and the other way round. Only add: new calls, and new
properties that can be missing. Never rename or remove one. A call an old agent doesn't know shows "Update it in Settings".
