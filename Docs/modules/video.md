# Video

A clip of about 4 seconds (97 frames, 24 a second), from a description, and a picture to start from if you like. LTX-2.5.

**Code:** `Src/Modules/Modelr.Modules.Video/VideoModule.cs`

| Option | Takes | Usually |
|---|---|---|
| `--prompt` | What happens | Needed |
| `--name` | File name | From the picture, or the prompt |
| `--picture` | A png, jpg or jpeg to start from | None |

```bash
modelr make video "waves rolling onto a rocky beach at dusk"
modelr make video "the fox looks up and runs off" --picture red-fox-snow.png
```

The clip is 768 x 512. With a picture it follows its shape: 512 x 768 for a tall one, 640 x 640 for one that is nearly square.

| AI model | Size | License |
|---|---|---|
| `ltx-2-5-q8` | About 75 GB | Lightricks' LTX-2 community license |

**Before setting it up:** agree to that license on Hugging Face with a free account, make a token there, and save it in the app under
Settings, Hugging Face.

**Needs:** uv, ltx-2-mlx's code and packages, ffmpeg, the model. A download that stopped carries on where it was.
**Memory:** Ollama's models are unloaded first.
**Progress:** the `Denoising` bar, which runs twice: 55% and 45% of the way to 95%.
