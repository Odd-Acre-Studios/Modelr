# Docs

**Find your task below and open only that page.** Each page stands on its own, says which files it is about, and links onward
only where you may need more. Nobody has to read all of this.

## Using it

| I want to... | Page |
|---|---|
| Know what the parts are, and which code holds what | [overview.md](overview.md) |
| Connect the PC to the Mac, or see why it won't connect | [connection.md](connection.md) |
| Make something in the app | [app/make.md](app/make.md) |
| See or change the queue in the app | [app/queue.md](app/queue.md) |
| Find, reuse or delete results in the app | [app/results.md](app/results.md) |
| Keep track of 3D prints, to print and printed | [app/prints.md](app/prints.md) |
| Make a pottery mold to print | [app/molds.md](app/molds.md) |
| Try out heroes, gear and rules of a game | [app/fight-lab.md](app/fight-lab.md) |
| Look at the Mac's gauges and files in the app | [app/the-mac.md](app/the-mac.md) |
| Change a setting in the app | [app/settings.md](app/settings.md) |
| See every `modelr` command | [cli/README.md](cli/README.md) |
| Make things from a terminal | [cli/make.md](cli/make.md) |
| Use the queue and results from a terminal | [cli/queue-and-results.md](cli/queue-and-results.md) |
| Call `modelr` from a script | [cli/scripting.md](cli/scripting.md) |
| Use the commands on the Mac itself | [cli/mac.md](cli/mac.md) |
| Make a game that Playtest runs, and make its runs fast | [modules/playtest.md](modules/playtest.md#making-a-game-work-with-it), [modules/playtest-speed.md](modules/playtest-speed.md) |
| Know what one module takes, makes and needs | [modules/README.md](modules/README.md), then that module's page |

## Taking over

[HANDOFF.md](HANDOFF.md): what the session before knew, as of 2027-01-01.

## Changing it

| I'm changing... | Page |
|---|---|
| A module, or adding one | [modules/adding.md](modules/adding.md) |
| What a module installs | [modules/requirements.md](modules/requirements.md) |
| How a job shows its progress | [modules/progress.md](modules/progress.md) |
| What a button or command does (shared by both) | [client.md](client.md) |
| The commands: a new one, options, help, output | [cli/internals.md](cli/internals.md) |
| A page of the app, or how it looks | [app/look.md](app/look.md) and that page's own doc |
| The agent's API | [agent/api.md](agent/api.md) |
| How jobs run, stop and are canceled | [agent/jobs.md](agent/jobs.md) |
| Heat, gauges | [agent/health.md](agent/health.md) |
| Files, settings, secrets or the database on the Mac | [agent/storage.md](agent/storage.md) |
| The download speed limit | [agent/downloads.md](agent/downloads.md) |
| Installing and updating the agent | [agent/updates.md](agent/updates.md) |
| Files and settings on the PC | [pc-files.md](pc-files.md) |
| How molds are made, or their sizes | [dev/moldkit.md](dev/moldkit.md) |
| Tests | [dev/testing.md](dev/testing.md) |
| A version, a release, the workflows | [dev/releasing.md](dev/releasing.md) |
| Something that fails now and then, or a strange workaround | [dev/quirks.md](dev/quirks.md) |
| Something that looks odd: was it decided? | [dev/decisions.md](dev/decisions.md) |

The rules for code are in [STANDARDS.md](../STANDARDS.md), what Modelr is for in [BRIEF.md](../BRIEF.md), and what is being
worked on now in [PROGRESS.md](../PROGRESS.md).

## Keeping these right

- One page for one subject. A page that needs two headings nobody would read together is two pages.
- A fact is on one page. Others link to it.
- A new page goes in the tables above. A new module has a page named after its id, with every input as `--input`.
- `DocsTests` and `ModuleDocsTests` fail on a dead link, a page missing from an index, a file named that is gone, or a module, input, AI
  model or command that isn't described.
