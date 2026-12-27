# Picture to 3D model

A textured GLB from one picture. pixal3d.cpp, after BiRefNet cuts out the background.

**Code:** `Src/Modules/Modelr.Modules.Model/ModelModule.cs`

| Option | Takes | Usually |
|---|---|---|
| `--picture` | A png, jpg or jpeg: a path here, or a name on the Mac | Needed |
| `--name` | File name | From the picture |

```bash
modelr make model --picture D:\Games\Art\barrel.png
modelr make model --picture barrel.png --name old-barrel
```

It makes two files: `barrel.glb`, and `barrel-cutout.png`, the picture without its background. If the 3D model looks wrong, look at
the cutout first: whatever is missing there is missing in the model.

The GLB is detailed and heavy (tens of MB) and faces backwards. [Game-ready](game-ready.md) fixes both.

| AI model | Size | License |
|---|---|---|
| `pixal3d-sv` | About 8 GB | MIT, apart from its image encoder (Meta's DINOv3 license) |

**Needs:** Apple's command line tools (it only checks: they need your password), cmake, ninja, pixal3d.cpp built from source, the models.
**Memory:** Ollama's models are unloaded first.
**Progress:** 10% for the background, then four passes from the tool's `[flow] 3/12` lines. The detailed shape has most of the bar.
