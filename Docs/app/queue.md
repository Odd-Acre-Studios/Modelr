# The Queue page

What is running, with its output as it comes, what waits, and what finished.

**Code:** `Src/Modelr.App/ViewModels/QueueViewModel.cs`, `Views/QueueView.axaml`. How jobs run: [../agent/jobs.md](../agent/jobs.md).

| Button | Does |
|---|---|
| Pause, Resume | Starts nothing more; the running job goes on. Resume also after the Mac paused for heat |
| Cancel | Stops the running job, or takes a waiting one out |
| Up, Down | Moves a waiting one |
| x, Clear | Takes finished ones off the list. Their results stay |

When a job failed, its own line says why, and the output above it often says more. The same from a terminal:
[../cli/queue-and-results.md](../cli/queue-and-results.md).

## Things to know when changing it

- Output is drawn once for each batch of lines. One control a line froze the window for minutes.
- Two answers can be on their way at once. Only the newest asked for is shown, or old jobs would come back.
