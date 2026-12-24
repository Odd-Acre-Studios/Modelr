"""Speaks some words in a voice made up from a description, a new voice for each file. Runs in mlx-audio's own Python, offline.

Arguments: the model's folder, the description, the words, a seed, then the WAV files to write.
One that rambles on past the end of the words isn't written.
"""

import sys
from pathlib import Path

import mlx.core as mx
import numpy as np
from mlx_audio.tts.utils import load_model
from scipy.io import wavfile

model_folder, description, words, seed, *outputs = sys.argv[1:]

model = load_model(Path(model_folder))

# About three times as long as the words take at an ordinary pace: past that the model has lost its way.
# Never more than the 30 seconds Voice lines takes.
longest = min(30, 3 + 0.2 * len(words))

for number, output in enumerate(outputs, 1):
    mx.random.seed(int(seed) + number)
    results = model.generate_voice_design(text=words, instruct=description, language="english", max_tokens=int(longest * 12.5))
    parts = [np.array(result.audio, dtype=np.float32).reshape(-1) for result in results]
    audio = np.concatenate(parts) if parts else np.zeros(0, dtype=np.float32)
    seconds = len(audio) / model.sample_rate
    if 0 < seconds < longest - 0.5:
        wavfile.write(output, model.sample_rate, audio)
    print(f"step {number}/{len(outputs)}: {seconds:.1f} seconds", flush=True)
