# Make 3D model game-ready

A light copy of a 3D model: fewer triangles, a new texture layout with the original's look baked onto it, facing forward, feet at
the origin. Blender does it.

**Code:** `Src/Modules/Modelr.Modules.GameReady/GameReadyModule.cs`, and `Modelr.Modules.GameReady.py`, the script Blender runs.

| Option | Takes | Usually |
|---|---|---|
| `--model` | A glb or fbx: a path here, or a name on the Mac | Needed |
| `--name` | File name | The model's, with `-game` |
| `--triangles` | 500 to 500000 | 30000 |
| `--height` | Height in meters, 0 to 1000. 0 leaves the size alone | 0 |

```bash
modelr make game-ready --model barrel.glb --triangles 3000 --height 1.1
modelr make game-ready --model D:\Games\Art\boss.fbx --triangles 60000
```

- The result is the same type as the input, with its textures inside.
- Textures are 2048 x 2048, or 1024 below 10000 triangles.
- A GLB is turned around, as the 3D models made here face backwards. An FBX keeps its direction.

It uses no AI model. **Needs:** Blender 5.3 or newer. Homebrew installs it, or updates one that Homebrew installed. One installed
another way is left alone, and it says to update it yourself.

**If it fails:** Blender now and then crashes while rebuilding the surface, at random. It tries once more by itself.

**Testing the script:** `MODELR_BLENDER=<path to blender>` makes `GameReadyTests` run it for real.
