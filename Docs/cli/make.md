# Making things from a terminal

```bash
modelr modules                                    # what there is
modelr make image --help                          # what it takes
modelr make image "a red fox in the snow"         # make it, watch it, save it
```

```text
Queued.
Saved     D:\Games\Art\red-fox-snow.png
```

What each module takes, with examples, is on its own page: [../modules/README.md](../modules/README.md).

## Options every module has

| Option | Does |
|---|---|
| `--times <number>` | Makes each one this many times, 1 to 100 |
| `--ai-model <name>` | Which AI model, for a module with several. Otherwise the one last chosen in the app, or its first |
| `--save-to <folder>` | Where on this PC. `foxes` is a folder where you are. Made if it isn't there |
| `--no-wait` | Only queues it. Get the results later with `modelr save` |
| `--port <number>` | Asks an agent on this computer |
| `--help` | Shows the module's options, choices and defaults |

It is `--ai-model` and not `--model` because Game-ready has an input called `model`: the 3D file.

## The module's own options

Each input is an option, by its id. One left out has its default. Both ways of writing work:

```bash
modelr make sound "a heavy door slamming" --seconds 2 --count 6
modelr make sound --prompt="a heavy door slamming" --seconds=2 --count=6
```

- **The prompt** can come without `--prompt`, in quotes. Without quotes it says so and does nothing.
- **Several prompts:** repeat `--prompt`. Each is its own job with its own name.
- **A value that starts with `--`** needs `=`: `--prompt="--odd"`.
- **The name** can be left out: it comes from the prompt's first words (`a mossy stone lantern` gives `mossy-stone-lantern`), or
  from the input file (`beaver.glb` gives `beaver-game`).

```bash
modelr make image --prompt "a red fox" --prompt "a blue whale" --times 3 --save-to art    # 6 pictures
```

## Files

Give a path on this PC, or the name of a file already on the Mac, as `modelr results` shows it. A path is tried first.

```bash
modelr make model --picture "D:\Games\Art\beaver.png"    # sent to the Mac first
modelr make model --picture red-fox-snow.png             # already there
```

Of several on the Mac with one name, it takes the newest.

**Folders:** an input that says so in `--help` takes a folder too, and can be repeated for more files and folders. They go as one zip,
up to 2 GB, sent again each time. Each keeps its place inside the folder you are in. `.git`, `.vs`, `.idea`, `.venv`,
`node_modules`, `__pycache__` and links stay behind.

```bash
modelr make blender --files art --files Assets/People.fbx --script art/build.py
```

## From an idea to a model for a game

```bash
modelr make image "a wooden barrel, plain background" --name barrel
modelr make model --picture barrel.png
modelr make game-ready --model barrel.glb --triangles 5000 --save-to D:\Games\Assets
```

## Setting a module up

One that isn't ready says what it would install, and how much it downloads. `setup` does it, and shows how it goes.

```bash
modelr setup sound
modelr setup voice --ai-model chatterbox-v3     # each AI model is set up on its own
```

## Where results go

`--save-to` if given; else the folder last used for that module in the app; else the results folder. With none of those, the file
stays on the Mac and it says so. Nothing is ever overwritten: a second `fox.png` becomes `fox-2.png`.

## Stopping

Ctrl+C stops watching. The job goes on. To really stop it: `modelr cancel`, on [queue-and-results.md](queue-and-results.md).
If the connection drops, it waits, connects again and still saves the result.
