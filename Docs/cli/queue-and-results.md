# The queue and results from a terminal

## The queue

```bash
modelr queue
```

```text
Queue     running
ed8747    image: a red fox in the snow. Running, 50%
4f3711    sound: a heavy door slamming. Waiting
7342ee    video: rain on a window. Failed in 12 s: The video couldn't be made (it ended with 1). The lines above say why.
```

Several can be running: [../agent/jobs.md](../agent/jobs.md#side-by-side). A playtest that shared the Mac says how much slower that made it.

The first line says why when it is paused or waiting, such as `paused. The Mac is too hot (level 2).`

The six characters are the end of the job's id. Any ending that fits only one job works:

```bash
modelr cancel ed8747     # running or waiting
modelr output 7342ee     # the end of what it said, also while it runs
modelr pause             # the running one goes on to its end
modelr resume            # also after the Mac paused it for heat
```

Changing the order and clearing finished ones are in the app: [../app/queue.md](../app/queue.md).

## Results

```bash
modelr results     # each one's name, and where it is
modelr save        # download what isn't here yet
```

```text
red-fox-snow.png  D:\Games\Art\red-fox-snow.png
barrel.glb        on the Mac
old-fox.png       D:\Games\Art\old-fox.png (only on this PC)
```

- `save` is for after `--no-wait` or Ctrl+C, when the app isn't open. The app saves everything by itself.
- Each result goes to the folder its job was queued with. If that is gone, it goes to the results folder, and says so.
- One you deleted from its folder, or removed in the app, isn't downloaded again.
- With no folder to put it in, it stays on the Mac and it says so. Choose one in the app, on the Results page.
