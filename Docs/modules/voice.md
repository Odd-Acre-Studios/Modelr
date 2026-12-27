# Voice lines

A line spoken in a voice you give it as a recording. Trimmed, and all equally loud.

**Code:** `Src/Modules/Modelr.Modules.Voice/VoiceModule.cs`; what it shares with Voice design is `Src/Modelr.Kit/Speech.cs`.

| Option | Takes | Usually |
|---|---|---|
| `--prompt` | What the character says, 500 characters at most | Needed |
| `--name` | File name | From the line |
| `--recording` | A wav, flac or mp3 of the voice, 3 to 30 seconds. About 10 is best | Needed |
| `--words` | The exact words in the recording. Only for Qwen3-TTS | From the recording, if Voice design made it |
| `--takes` | How many, 1 to 20 | 3 |
| `--intensity` | 0 (flat) to 1 (dramatic). Only for Chatterbox | 0.5 |
| `--effect` | `none`, `deep`, `monster`, `ghost` or `radio` | `none` |

```bash
modelr make voice "Fresh bread! Get it while it's warm." --recording baker.wav
modelr make voice "You should not have come here." --recording boss.wav --ai-model chatterbox-v3 --intensity 0.9 --effect monster
modelr make voice --prompt "Who goes there?" --prompt "Halt!" --recording guard.wav --takes 5
```

| AI model | Good for | Size | License |
|---|---|---|---|
| `qwen3-tts-base` | Everyday lines. It copies the recording's mood, so use one recording for each mood | About 4.5 GB | Apache 2.0 |
| `chatterbox-v3` | Bosses and drama: its intensity can be turned up | About 3.2 GB | MIT |

Only use a recording you may use. For a voice that is nobody's, make one with [Voice design](voice-design.md).

- Makes 24 kHz mono WAVs, at -18 LUFS.
- `deep` and `monster` lower the voice and make the speaker sound bigger; `ghost` wavers and echoes; `radio` is thin and squeezed.
- A take that went wrong is left out. If none came right, the job fails: try a cleaner recording.

**Needs:** uv, mlx-audio, ffmpeg, and the chosen AI model. It downloads nothing while speaking.
