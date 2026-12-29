# Blender

Runs your own Blender script on the Mac, with the folder it belongs to, and brings back every file it makes or changes. Or renders
a `.blend`. For anything a script can make: props, textures, mockups, people from MPFB.

**Code:** `Src/Modules/Modelr.Modules.Blender/BlenderModule.cs` runs it, `Project.cs` finds what it made, `BlenderFiles.cs` installs
the add-ons. Three scripts run in Blender: `Modelr.Modules.Blender.start.py`, `.render.py` and `.preview.py`.

| Option | Takes | Usually |
|---|---|---|
| `--files` | A py, zip or blend: a path here, or a name on the Mac. Or a folder. Repeat it for more | Needed |
| `--args` | What to give the script. Repeat it for one job each | Nothing |
| `--script` | Which script to run, such as `art/models/build.py` | The only one there is |
| `--name` | File name, for the preview and the zip | The file's or folder's |
| `--results` | `files`, or `zip` to keep each in its folder | `files` |
| `--preview` | `yes` or `no`: a picture of the models it makes | `yes` |

```bash
modelr make blender --files pot.py                                        # one script that needs nothing else
modelr make blender --files art/models --script art/models/build.py --args "barrow {out}" --save-to out
modelr make blender --files art --files Assets/People.fbx --script art/check.py --results zip
modelr make blender --files pot.blend                                     # a render from its own camera
```

## Writing a script for it

A script that works with `blender -b -P script.py -- <args>` works here, as it is. It needn't know it is on a Mac.

- **Arguments** come after `--` in `sys.argv`, as always. Quotes keep words together.
- **`{out}`** in `--args` becomes an empty folder. Everything the script puts there is a result.
- **Files it makes or changes in its own folder** are results too, so a script that writes to `../Assets/Pots` needs no change.
  Send that folder as well if the script doesn't make it.
- **Run from the folder you are in.** Each file sent keeps its place inside it, so a script finds its neighbors as it does here.
- **Paths:** use `pathlib` or `/`. A Mac has no drive letters, and `Pot.png` and `pot.png` can differ.
- **Printing `step 3/8`** moves the progress bar.

```python
import pathlib, sys
import bpy

out = pathlib.Path(sys.argv[-1])
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.mesh.primitive_cylinder_add(radius=0.3, depth=0.4)
bpy.ops.export_scene.fbx(filepath=str(out / "pot.fbx"))
```

```bash
modelr make blender --files pot.py --args "{out}"
```

## For an agent, such as Claude Code

Write the script, run the command, look at the preview, correct the script, run it again. The command waits, saves the results and
ends with 1 if the script failed, saying the error, the file and the line. All it printed: `modelr output <job>`.
See [../cli/scripting.md](../cli/scripting.md).

## What comes back

- **The preview**, `<name>-preview.png`: four sides of one model, or up to 36 models with their names. It reads glb, gltf, fbx, obj and
  blend. Colors painted on the points show too. It is only for looking: a game's own shaders look different.
- **The files**, each by itself. As one zip if you ask, for more than 40, or if one has no ending. Unpack it over the folder you sent
  from, and everything lands in its place.
- `.blend1`, `.pyc` and empty files don't come back.

## What it runs with

Blender 5.3 or newer, with its own add-ons, Rigify, MPFB 2.0.18 with the MakeHuman assets, and Mixamo Rig 1.2.3, all turned on.
They live in a Blender home of Modelr's own, `tools/blender-home`, so Blender's settings on the Mac are neither used nor changed.
`APPDATA` points into it, so a script that looks for MPFB's files where Windows has them finds them.

**Needs:** Blender from Homebrew, about 2 GB, and 460 MB of add-ons and assets. Each is one fixed version, checked by its sha256.

**Speed:** modeling takes about as long as on a fast PC. Eevee is quick. Cycles uses the Mac's graphics, and is many times slower
than on a large NVIDIA card. A script that asks for `"OPTIX"` or `"CUDA"` gets `"METAL"`: only the copy on the Mac is changed.

**Safety:** a script can do whatever the agent's user can on that Mac. Only send scripts you would run yourself.

**Trying it for real:** `MODELR_BLENDER=<path to blender>` makes `BlenderTests` use it.
