# 424 powertrain audio review

Listening target: [Mitch Evans' London pole lap, 26 July 2025](https://www.youtube.com/watch?v=J2fR4bdrepQ), Jaguar I-TYPE 7 / GEN3 Evo.

The London-inspired **2026** sound is the project default, using the saved tuning
preset. The original gear-whine sound remains available as **2025** in Editor sound
tuning for historical comparison. Its contribution to the 2026 gear-texture blend
is also retained.

The candidate is original procedural audio, tuned to relative harmonic levels measured
from the London soundtrack. No reference audio is embedded or redistributed. The
recording mixes motors, transmission, tyres, wind, reflections and microphone processing;
this is a reference-informed approximation, not an isolated or verified Jaguar motor model.

The retained [analysis](london-reference-analysis.json) uses 2–69 seconds of the lap,
an 8192-sample Hann STFT with 75% overlap, and a salient 550–1400 Hz ridge. Median
upper-harmonic levels from rising-pitch windows inform the drive blend; falling-pitch
windows inform regen. These are overlapping analysis windows, and pitch slope is a
proxy rather than measured torque. There is no synchronized Jaguar RPM or torque:
the six-cycles-per-sound-revolution main tone mapping remains a tuning assumption,
not inferred Jaguar geometry. Current MguCore channels are effective axle RPM/torque
(the current torque map tops out at 2800 RPM), whereas the historical 2021 CSV uses
roughly tenfold higher RPM. `referenceRpmScale` defaults to 10 for the live audition;
torque is divided by the same scale to preserve mechanical power in the sound input.
This is audio-only normalization, not a change or claim about physical reduction ratios.
`referencePitchMultiplier` defaults to 0.85 and independently scales tonal frequency;
it leaves normalized torque, load blending, noise texture and physics unchanged.
A value of 1 reproduces the previous corrected audition's pitch.
Most of the mixed recording's broadband energy is left to the existing tyre/wind
systems; the motor adds restrained, independently seeded 900–6000 Hz texture.

To reproduce the numeric reference summary, supply your local 16-bit PCM WAV to:

```sh
python3 Tools/AudioReview/analyse_reference.py /path/to/london.wav --output /private/tmp/london-analysis.json
```

The optional analysis tool requires NumPy/SciPy in a separate analysis environment.
It reads at most 120 seconds / 60 MB; it does not download media or install dependencies.
Runtime and replay rendering still require no added packages. Listening acceptance,
in-Editor playback and full cockpit/exterior review remain separate checks.

`MGUAudioUpdater` starts both axles with the 2026 sound on every enable.
`useReferenceMotorSound` is a nonserialized comparison flag controlled by Editor
sound tuning; scenes and prefabs cannot persist the 2025 comparison as a default. `referenceVolume` sets its common gain; each axle's `fullLoadTorque` sets
the torque corresponding to full sound intensity (initially 400 Nm).
`referenceGearTexture` controls the old loop layer, initially 20%; legacy volume
is clamped before this multiplier, so high torque cannot defeat the chosen blend. Both motors
retain their own existing AudioSource, position, rolloff, mixer and camera filtering.
The prototype uses absolute RPM for tonal frequency and mechanical power sign for
drive/regen classification, including reverse. It smoothly blends load changes and
fades at standstill. It changes audio only, not physics or telemetry contracts.

One DSP voice per axle runs `OnAudioFilterRead` at the output buffer cadence. A
1024-sample unity-valued non-streaming carrier drives each temporary source; there is no managed
PCM-reader callback or streamed RPM read-ahead. The voice follows the original source
transform, spatial curves and mixer routing, with a matching cockpit low-pass filter
after the generator. The DSP multiplies the incoming per-channel native signal
rather than replacing it, preserving distance attenuation, panning, source gain and
silence. Each temporary source stays attached to its original axle-source transform.
The authored distance-dependent spatial-blend curve must never be replaced by a
per-frame `spatialBlend` scalar assignment: that leaves a nearly 2D constant tone.
For 2026, the exterior end of the blend becomes fully 3D and custom rolloff reaches
zero at the source's authored maximum distance (110 m on the base car). Both motor
and gear texture use this profile in every camera mode. Switching to 2025 restores
the original authored curves, including their historical distant-volume floor.
Disable restores the original source and destroys the temporary
source and clip. The original motor component and settings references stay intact.
The callback has bounded work per audio sample with no allocation, Unity API calls,
network work or background scans. At most two existing gear-loop sources additionally
play while texture is above zero; both share the original clip asset. Zero texture,
pause and disable stop these loops. The original-sound mode keeps its full legacy
level and ignores the texture control. At 48 kHz, the pair evaluates at most 576,000 sine
terms per second. Actual Unity audio-thread load and device latency remain unmeasured.

## Editor sound tuning

Choose **PERRINN 424 → Development → Audio → Sound tuning**, then press Play
in a 424 driving scene. The checked menu item activates the reusable bottom-centre
panel. Choose the menu again to close it and return to the 2026 project sound
and restore the car's pre-audition tuning settings. The tool starts inactive in a new Editor session. Each activation starts with 2026 selected; the 2025 comparison is session-only.

**2025 / 2026** compare the original gear whine with the London-inspired blend.
**F8** also switches modes while the Game View has focus; it uses IMGUI events,
compatible with the project's Input System setting. **Tone / Volume** switches
between the two control pages. Sliders and **− / +** buttons adjust in percentage
points; narrow Game Views retain the buttons.

- **Pitch** scales tonal frequency independently of torque and physics.
- **Gear texture** blends the original axle `gearwhine.wav` loops into 2026 sound.
- **Power / Regen** independently scale 2026 sound's level (0–200%), including
  its gear texture. Mechanical power sign handles reverse correctly.
- **Torque curve** is 100% for a linear normalized-load response. Below 100%
  makes partial torque louder; above 100% makes it quieter. The range is 25–200%.
  Full-load intensity is unchanged. Existing coast sound remains at zero torque.

The original sound remains the comparison baseline and ignores these adjustments.
The synthesized gain and torque transitions are smoothed on the audio thread.
The old texture layer retains Unity's source-volume ceiling, so boosting its level
can saturate that layer at high torque; reduce texture when judging the motor alone.

**Save** writes all five settings to
[MotorSoundSettings.asset](../../Assets/Resources/Drive424/MotorSoundSettings.asset)
using `AssetDatabase.SaveAssetIfDirty`. It saves no scene, prefab or unrelated dirty
asset. The preset is versionable project content, loaded by both axle motors when
enabled in future Editor sessions and builds. Unsaved changes are Editor-session
values; saved settings survive restarting Unity. The saved preset is preserved when changing the project sound default.

The panel, session snapshots and controller are Editor-only. Attachment responds to
Play Mode, scene loading and motor-enable events, with no recurring scene scan.
An assembly reload reconnects the controls and preserves per-car restoration values.
No panel or authoring controller is included in player builds. The project preset
and synthesis settings are runtime content.

## Unity cockpit capture

With one shared 424 driving scene loaded and Play Mode stopped, choose
**PERRINN 424 → Development → Audio → Record cockpit before and after**.
The Editor-only `MguCockpitRecording` harness records two fresh autopilot passes
into `Temp/424-cockpit-review`: original gear-whine motors, then the reference blend.
Existing output files are protected from overwrite. Each pass warms up for 90 frames
and captures 600 frames at 30 fps (20 seconds), 1280×720, with Unity Recorder's full
stereo audio mix and the Driver camera. Diagnostic overlays are excluded from video.
The cockpit filter, tyre/wind/other sounds and source gains remain active. A common
0.2 listener gain gives recording headroom; it is restored with the other global
settings after completion. Scenes and prefabs are never saved by the harness.
Motion hardware and lap-file writing are disabled on runtime instances only.

Frame telemetry and per-pass reports establish whether the trajectories, RPM/torque,
cockpit selection and filters match. After the second capture, the harness checks
both motors pause, resume, restore original clips on disable, re-enable, and switch
between treatments. Playback is capped by a ten-minute job deadline; early exit or
compilation interrupts the capture. A pending second pass can resume after a reload.
A `Temp/424-cockpit-request.json` file with an absolute `output` directory queues
one local capture for the first two minutes after assembly reload; `resumeAfter: true`
requires a completed baseline and records only the missing after pass. There is no
network listener or player-build inclusion. Unity clears Temp at Editor startup.

Unity Recorder briefly pauses time while preparing frames; this is expected offline
capture behaviour. `AudioSource.isPlaying`/source discovery during offline recording
is not a reliable full-mix inventory. Validate the recorded signal and direct motor
references instead. Editing scripts while capturing invalidates that take; finish the
capture before changing its harness.

## Replay comparison

From the repository root, using the installed Unity 2021.3 Mono toolchain:

```sh
python3 Tools/AudioReview/render.py --output /private/tmp/424-audio-review-output
```

Optional `--start 67 --duration 18` selects seconds in the first complete run of
`Assets/Replays/Telemetry CSV/Telemetry 2021-06-07 1550 UTC - 01 MGUs and Platform.csv`.
Each render is limited to 60 seconds; the default is the 67–85 second section.
`--unity-contents` selects another compatible installed Unity toolchain. No packages
are installed. The renderer stops at the first timestamp reset in the recording.

Outputs are 48 kHz mono WAVs: before, after, and before followed by a one-second gap
and after. `telemetry-section.csv` contains the interpolated 50 Hz inputs. Both
treatments receive the same RPM/torque data. The candidate uses the same `MguMotorSound` signal implementation.
This historical CSV is already in its old RPM range and therefore uses scale 1; it
does not validate the current live axle-channel normalization or Unity DSP routing. The baseline reconstructs the original prefab's
gear-whine loop and gain laws, including Unity's pitch and volume clamps, with
linear sample interpolation. RMS is matched across the whole section, with shared
peak headroom and 20 ms endpoint fades; this is approximate loudness matching.

These are isolated powertrain auditions, not captured Unity gameplay. They exclude
spatial attenuation, cockpit filters, Doppler, tyre/wind sounds and track reverb.
Unity's resampling and source scheduling may differ from the offline baseline.
An in-Editor A/B drive is the next acceptance check after listening to the candidate.

`MguMotorSoundTests` is the focused Unity EditMode fixture for signal behaviour,
reverse, invalid inputs, transitions, overload/sample-rate bounds, repeatable independent
axle texture, live axle-unit normalization, interleaved DSP frames and relative
harmonic balance against the selected reference windows. Static harmonic matching
does not establish perceptual similarity or correct dynamic playback. Per-channel
gain and silent-input regressions guard against bypassing native spatial controls. Compilation
against the installed Unity/VPP assemblies and running its pure signal tests under
Mono do not establish in-Editor playback, pause/re-enable or hot-reload correctness.

## Paired-car powertrain audio

The paired car retains its own `MGUAudioUpdater` and enables only its front/rear
axle sources. Its existing local vehicle simulation supplies RPM/torque; no audio
channel or protocol change is added. Copied runtime DSP children are removed before
activation and regenerated for the remote car. Other-car axles are fully 3D and
exclude the owner's cockpit low-pass filter. The clone never enables a camera or
listener. `Drive424PairMotorAudio` gates playback using the existing 250 ms input
freshness check, with one cached motor array per clone and no scene scans. Stale
input, component disable and clone disposal stop both layers. There is at most one
remote car in the current paired session: two additional DSP voices and at most
two original gear-loop sources, sharing the existing clip. This adds powertrain
audio only; other remote-car audio systems remain disabled.
