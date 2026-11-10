#!/usr/bin/env python3
"""Summarize the London reference's narrowband harmonic balance (requires numpy/scipy)."""
import argparse
import hashlib
import json
from pathlib import Path
import wave

import numpy as np
from scipy.io import wavfile
from scipy.signal import medfilt, stft

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("wav", type=Path)
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
if args.wav.stat().st_size > 60_000_000:
    parser.error("Reference must be at most 60 MB.")
with wave.open(str(args.wav)) as wav:
    if wav.getnframes() / wav.getframerate() > 120 or wav.getsampwidth() != 2:
        parser.error("Use a 16-bit PCM WAV of at most 120 seconds.")
rate, audio = wavfile.read(args.wav)
audio = audio.astype(np.float64) / 32768
if audio.ndim == 2:
    audio = audio.mean(axis=1)
frequencies, times, spectrum = stft(audio, rate, nperseg=8192, noverlap=6144)
power = abs(spectrum) ** 2
band = (frequencies > 550) & (frequencies < 1400)
indices = np.flatnonzero(band)[np.argmax(power[band, :], axis=0)]
base = medfilt(frequencies[indices], 5)
contrast = power[indices, np.arange(len(times))] / (np.median(power[band, :], axis=0) + 1e-20)
valid = (times > 2) & (times < 69) & (contrast > 30)
slope = np.gradient(base, times)
result = {
    "reference": "https://www.youtube.com/watch?v=J2fR4bdrepQ",
    "inputSha256": hashlib.sha256(args.wav.read_bytes()).hexdigest(),
    "method": "8192-sample Hann STFT, 75% overlap; strongest 550–1400 Hz ridge; "
              "5-frame median; >30x band-median salience; 2–69 s; ±35 Hz harmonic bands.",
    "limitations": "Rising/falling pitch is a proxy, not torque telemetry. Multiple sources, "
                  "tyres, wind, room reflections and microphone processing remain mixed. "
                  "The selected band cannot establish absolute motor RPM or shaft order.",
    "groups": {},
}
for name, mask in [("risingPitch", valid & (slope > 20)), ("fallingPitch", valid & (slope < -20))]:
    selected = np.flatnonzero(mask)
    if not len(selected):
        raise ValueError("No salient reference windows found.")
    reference = np.array([power[abs(frequencies - base[j]) < 35, j].sum() for j in selected])
    harmonics = []
    for order in range(1, 7):
        energy = np.array([power[abs(frequencies - base[j] * order) < 35, j].sum() for j in selected])
        harmonics.append(round(float(np.median(10 * np.log10(energy / reference + 1e-20))), 2))
    result["groups"][name] = {
        "windows": len(selected),
        "selectedRidgeHzP05P50P95": np.percentile(base[mask], [5, 50, 95]).round(2).tolist(),
        "harmonicDbRelativeToFirst": harmonics,
    }
args.output.write_text(json.dumps(result, indent=2) + "\n")
print(json.dumps(result["groups"], indent=2))
