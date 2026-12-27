# Voice design

New voices from a description, with no recording of anyone. Keep the one you like, and use it in [Voice lines](voice.md).

**Code:** `Src/Modules/Modelr.Modules.VoiceDesign/VoiceDesignModule.cs`, and `Src/Modelr.Kit/Speech.cs`

| Option | Takes | Usually |
|---|---|---|
| `--prompt` | What the voice is like: age, tone, pace, accent and mood | Needed |
| `--name` | File name | From the description |
| `--words` | What it says, 60 to 300 characters, about 10 seconds | A short passage about a dark road |
| `--takes` | How many voices to choose from, 1 to 20 | 4 |

```bash
modelr make voice-design "an old blacksmith, deep and gravelly, slow, tired but kind" --name smith
modelr make voice "Your sword is ready." --recording smith-2.wav
```

- Each take is a different voice. Voice lines copies the mood too, so have it say something in the mood you want.
- The words are kept inside the WAV. Voice lines reads them, so `--words` isn't needed there. Editing the file can lose them.

| AI model | Size | License |
|---|---|---|
| `qwen3-tts-voice-design` | About 4.5 GB | Apache 2.0 |

**Needs:** uv, mlx-audio, ffmpeg, the model.
