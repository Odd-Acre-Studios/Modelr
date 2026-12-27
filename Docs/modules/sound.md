# Sound effects and music

WAVs from a description, ready for a game. Stable Audio 3, then ffmpeg.

**Code:** `Src/Modules/Modelr.Modules.Sound/SoundModule.cs`

| Option | Takes | Usually |
|---|---|---|
| `--prompt` | What it sounds like | Needed |
| `--name` | File name. Each version gets `-1`, `-2` | From the prompt |
| `--seconds` | 1 to 360 | 3 |
| `--count` | How many versions, 1 to 20 | 4 |
| `--kind` | `effect` or `music` | `effect` |
| `--repeat` | `once` or `loop` | `once` |

```bash
modelr make sound "a heavy wooden door slamming, stone hall" --seconds 2
modelr make sound "wind through pine trees" --seconds 20 --repeat loop --count 2
modelr make sound "calm village theme, lute and flute" --kind music --seconds 90 --count 1
```

## What it does to the sound

- **Effect, once:** silence cut off both ends, a short fade out, mono.
- **Loop:** made 1 second longer (2 from 6 seconds up), and that extra blended from the end into the start, so it repeats without a click.
- **Everything:** rumble below 25 Hz removed (100 Hz for a looping effect), and the loudest point set to -1 dB.
- A version that comes out silent is left out, and the job says so.

The tags its makers recommend, such as `TrackType: SFX`, are added unless your prompt has a `TrackType:` of its own.

| AI model | Size | License |
|---|---|---|
| `stable-audio-3-medium` | About 5 GB | Stability AI Community License |

**Needs:** uv, Stable Audio 3's code and Python packages (locked to 2026-11-25, the day of the pinned code), ffmpeg.
**Progress:** each version has its share of the bar.
