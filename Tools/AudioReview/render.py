#!/usr/bin/env python3
"""Render one bounded, RMS-matched 424 powertrain comparison without opening Unity."""
import argparse
from pathlib import Path
import subprocess
import tempfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--output", type=Path, required=True)
parser.add_argument("--start", type=float, default=67)
parser.add_argument("--duration", type=float, default=18)
parser.add_argument("--unity-contents", type=Path, default=Path(
    "/Applications/Unity/Hub/Editor/2021.3.45f2/Unity.app/Contents"))
args = parser.parse_args()
if args.start < 0 or not 0 < args.duration <= 60:
    parser.error("Start must be nonnegative; duration must be between 0 and 60 seconds.")
root = Path(__file__).resolve().parents[2]
mono = args.unity_contents / "MonoBleedingEdge/bin"
with tempfile.TemporaryDirectory(prefix="424-audio-review-") as scratch:
    executable = Path(scratch) / "RenderReview.exe"
    subprocess.run([str(mono / "mcs"), "-out:" + str(executable),
                    str(root / "Assets/Scripts/Audio/MguSoundDynamics.cs"),
                    str(root / "Assets/Scripts/Audio/MguMotorSound.cs"),
                    str(Path(__file__).with_name("RenderReview.cs"))], check=True, timeout=30)
    subprocess.run([str(mono / "mono"), str(executable), str(root),
                    str(args.output.resolve()), str(args.start), str(args.duration)],
                   check=True, timeout=60)
