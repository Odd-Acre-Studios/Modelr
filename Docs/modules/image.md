# Image

A 1024 x 1024 PNG from a description. FLUX.2 klein 4B through mflux, in four steps.

**Code:** `Src/Modules/Modelr.Modules.Image/ImageModule.cs`

| Option | Takes | Usually |
|---|---|---|
| `--prompt` | What you want to see | Needed |
| `--name` | File name | From the prompt |

```bash
modelr make image "a red fox in the snow, soft light"
modelr make image "a wooden barrel, front view, plain gray background" --name barrel --times 4
```

For a picture that becomes a [3D model](model.md): one object, all of it in view, on a plain background.

| AI model | Size | License |
|---|---|---|
| `flux2-klein-4b` | About 15 GB, downloaded with the first picture, not at setup | Apache 2.0 |

**Needs:** uv, mflux 0.24.0. **Progress:** mflux's bar of 4 steps; its other bars don't count.

**If it fails:** "mflux didn't make the picture" means the reason is in the job's output, on the Queue page.
