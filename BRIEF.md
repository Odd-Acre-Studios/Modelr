# Modelr: a desktop app for AI tools on a Mac

What Modelr does. `STANDARDS.md` says how it is built.

## What it's for

Matt runs AI tools on an Apple silicon Mac with no screen attached: pictures, sound, 3D models and video. Until now that
meant SSH and one script that kept growing and had to be copied over again for every change.

Modelr replaces the script. An agent on the Mac does the work, and an app on the PC queues it, shows progress and brings
the files back. Each tool is a separate module. Adding one doesn't affect the others, and the app needs no change for it.

## The shape

| Part | What it is | Where it runs |
|---|---|---|
| Agent | API, job queue, modules | Mac |
| App | Avalonia desktop app | Windows PC |

The agent keeps working through its queue when the PC is off.

The first five modules are Image, Sound, 3D model, Game-ready and Video, built in that order (`STANDARDS.md`). Playtest,
Voice and Voice design came after them.

## Nothing about one person's setup is in the code

The repo is public. Addresses, user names, aliases, ports, folders and program names to watch for are all settings, filled
in through the app. The code has no real values in it, not even as defaults or examples.

| Where | What |
|---|---|
| Settings on the PC | Mac's address, SSH port and user, alias name, key file, `ssh` program and config file, results folder, Unity folder |
| Windows Credential Manager | Anything secret the PC has to keep |
| Settings on the Mac, edited in the app | Data folder, heat limit, programs to wait for, download speed limit |
| On the Mac, readable only by its user | Hugging Face token |

## Connection

Set up in the app, under Settings:

1. **Details:** address, port, user, and the name you want for the alias.
2. **Create alias:** shows exactly what it will add to your SSH config, then adds it after you agree. It keeps a backup,
   writes only its own marked section, and never changes another entry. If the name is taken, it says so.
3. **Create key:** for a Mac that doesn't accept a key from this PC yet. It makes one and opens a terminal to
   copy it over. You type the Mac's password there, so Modelr never sees it.
4. **Test connection:** says what works and what to fix.
5. **Connect via SSH:** opens a terminal on the Mac, using the alias.
6. **Install agent:** shows what it will do on the Mac, then does it after you agree.

A Mac's identity is confirmed the first time, and Modelr never turns that check off. If it changes later, Modelr stops and
says so.

## Agent rules

1. **One job at a time.** All modules share one GPU and one pool of memory. Jobs wait in a queue that can be reordered.
2. **Listen on `127.0.0.1` only.** There's no login, so it must never be reachable from the network. Reject requests whose
   `Host` isn't `localhost` or `127.0.0.1`, and any with an `Origin` header, so web pages can't use it.
3. **Keep jobs in SQLite.** If the agent restarts mid-job, mark that job "interrupted". Don't rerun it by itself.
4. **Cancel must stop everything** the module started. Check nothing is left.
5. **Watch the heat.** `notifyutil -g com.apple.system.thermalpressurelevel` ends with a number, and 0 is normal. Show it in
   the app. At the limit (2 unless changed), stop the job and pause the queue. Log every change, and keep each job's
   highest level with the job.
6. **Wait for named programs.** While a program listed in settings is running, such as a benchmark, start nothing.
7. **Start at boot** as a LaunchDaemon, running as the user chosen at setup, never as root. Set `HOME` and `PATH` in its
   plist, because daemons don't get shell settings.
8. **Never log or return secrets.**
9. **Run programs from a list of arguments, never a shell string.** Prompts can contain quotes, `$` and anything else.
10. **Check every value on the Mac** as well as in the app.
11. **Only accept results inside the output folder,** after resolving links. Never overwrite a file: add `-2`, `-3` and so on.
12. **Free the memory first** for modules that need it: unload Ollama's models and wait until they're gone.

### API

Use ids, never paths.

| Call | Does |
|---|---|
| `GET /status` | Version and update, heat, free disk space, current job, language models in memory |
| `GET /health` | The gauges, for the last few minutes |
| `GET /update`, `POST /update/check`, `POST /update` | Which version, whether there is a newer one, what is holding it up; look now; install it |
| `GET /modules` | Every module, its inputs, and whether it is ready |
| `GET /modules/{id}/setup` | What setting it up would install and download |
| `POST /jobs` | Queue a job: run a module, or set one up |
| `GET /jobs`, `GET /jobs/{id}` | Queue and history |
| `POST /jobs/{id}/cancel`, `POST /jobs/{id}/move` | Manage the queue |
| `POST /queue/pause`, `POST /queue/resume` | Hold or continue |
| `GET /events` | Live updates (server-sent events): progress lines, state, heat, health |
| `POST /files` | Send an input file from the PC |
| `GET /files/{id}` | Fetch a result, with range support |
| `GET /settings`, `PUT /settings` | The agent's settings |
| `PUT /secrets/{name}`, `DELETE /secrets/{name}` | Set or remove a secret. There is no call to read one |

### Health

Live gauges of the Mac, to watch while it works. They are for looking at; the heat rule above acts on its own.

- Heat level, processor, graphics, memory and swap, and free disk. Temperatures, fan speed and power too, if they can be
  read without `sudo`.
- Each gauge shows the last few minutes as well as now, and which job was running.
- Read every second or two while someone is watching, and only as often as the heat rule needs when nobody is.
- A reading the Mac can't give says so. It never shows as 0.

## App rules

1. **The app opens the connection itself,** by running `ssh` with the alias from settings and forwarding one free port to the
   agent. It adds no other forwards.
2. Reconnect by itself after sleep or a network drop, and show clearly when the Mac can't be reached. End the `ssh` process
   when the app closes.
3. Results go to the folder in settings. Never overwrite a file on the PC. Download to a temporary name, then rename.

Screens:

- **Make:** pick a module, fill in its form, queue it. Allow several prompts at once, one per line.
- **Queue:** what's running with live output, what's waiting, heat, pause, cancel, reorder.
- **Health:** the gauges, always in view as a small strip, and larger with their history on a page of their own.
- **Results:** newest first, with picture previews and play buttons for sound and video. Open a 3D model in the default
  Windows app for now.
- **Modules:** what's ready, what each one is missing, set up and repair.
- **Settings:** connection, folders, secrets, updates.
- **Use as input:** send a result into another module, such as picture to 3D model to game-ready.
- **Send to Unity:** copy a result into a folder inside a Unity project's `Assets`.

## Phases

Stop after each one so Matt can try it.

1. **Agent and queue,** tested on the PC with a fake module. Tests must cover odd prompts (quotes, `$`, newlines, emoji),
   cancel, a restart mid-job, two jobs queued together, a result outside the output folder, and a broken module that leaves
   the others working.
2. **Install and update on the Mac:** one command to install, one to update, going back by itself if a new version doesn't
   work. It always says which version it is on and what is keeping it from updating. Real heat and health readings.
3. **The app and its connection:** Settings, alias, key, test, Connect via SSH, updating the agent, then Make, Queue, Health
   and Results.
4. **The modules,** one update at a time: Image, Sound, 3D model, Game-ready, Video. Then "use as input" and "send to Unity".
5. **Overnight runs:** queue a long list, then see a morning summary of what worked, what failed and why.

## Leave alone

- Don't open any port to the network, and don't change Ollama's settings.
- Don't add accounts, cloud services or analytics.
- Ask before running anything on the Mac that installs, deletes or needs `sudo`.
