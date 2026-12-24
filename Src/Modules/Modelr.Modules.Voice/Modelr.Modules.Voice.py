"""Speaks one line in the voice of a recording, once for each file to write. Runs in mlx-audio's own Python, offline.

Arguments: the model's kind (qwen or chatterbox) and folder, the folder of Chatterbox's speech tokenizer, the recording
(24 kHz WAV), the words in it (or nothing), the line, a seed, the intensity, then the WAV files to write.
A take that rambles on past the end of the line isn't written.
"""

import sys
from pathlib import Path

import huggingface_hub
import mlx.core as mx
import numpy as np
from scipy.io import wavfile

kind, model_folder, tokenizer_folder, recording, words, line, seed, intensity, *outputs = sys.argv[1:]

# Chatterbox asks Hugging Face for its speech tokenizer as it loads. Modelr has already downloaded and checked it.
huggingface_hub.snapshot_download = lambda *args, **kwargs: tokenizer_folder

from mlx_audio.tts.utils import load_model  # noqa: E402

model = load_model(Path(model_folder))

# About three times as long as the line takes at an ordinary pace: past that the model has lost its way.
longest = 3 + 0.2 * len(line)

if kind == "chatterbox":
    strength = float(intensity)
    options = {
        "conds": model.prepare_conditionals(recording, model.sample_rate, strength),
        "exaggeration": strength,
        # Its makers' advice: more intensity speeds the voice up, and a lower weight slows it down again.
        "cfg_weight": 0.3 if strength >= 0.7 else 0.5,
        "lang_code": "en",
        "max_new_tokens": int(longest * 25),
    }
else:
    options = {"ref_audio": recording, "ref_text": words or None, "lang_code": "english", "max_tokens": int(longest * 12.5)}

for number, output in enumerate(outputs, 1):
    mx.random.seed(int(seed) + number)
    parts = [np.array(result.audio, dtype=np.float32).reshape(-1) for result in model.generate(text=line, verbose=False, **options)]
    audio = np.concatenate(parts) if parts else np.zeros(0, dtype=np.float32)
    seconds = len(audio) / model.sample_rate
    if 0 < seconds < longest - 0.5:
        wavfile.write(output, model.sample_rate, audio)
    print(f"step {number}/{len(outputs)}: {seconds:.1f} seconds", flush=True)
