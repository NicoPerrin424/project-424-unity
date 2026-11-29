# Track rendering benchmark

Use an independent snapshot of the current Unity working tree, including untracked circuit assets and their metadata. Keep the main Editor and source work untouched. Do not add the copy to Unity Hub. Exclude temporary `Assets/Private` authoring helpers and pending `Library/*.request` files from a copied Library: those are live task state, not benchmark inputs. Record source hashes and keep the snapshot frozen while measuring.

`stage.py` copies this harness into `Assets/TrackPerformance`, derives a diagnostic route from Spa's existing centreline, and mutes only the copy's master volume. Audio processing stays enabled. It requires the Spa optimization tool in `Assets/Locations/Spa/Editor`. The benchmark is a native development player with Metal, not an Editor FPS measurement. Original game scripts, physics, canvases and cameras are disabled in generated benchmark scenes; one common cockpit camera and the shared car visuals remain. Source driving scenes are not changed by baseline preparation.

Run from the independent copy, using the Unity 2021.3.45f2 executable directly:

```sh
python3 Tools/TrackPerformance/stage.py

/Applications/Unity/Hub/Editor/2021.3.45f2/Unity.app/Contents/MacOS/Unity \
  -forgetProjectPath -batchmode -projectPath "$PWD" -buildTarget StandaloneOSX \
  -executeMethod TrackPerformanceBuild.Baseline -quit \
  -logFile "$PWD/PerformanceResults/baseline-build.log"
```

`Baseline` restores the original Spa renderers only in the generated diagnostic scene, even when the source scene is already optimized. `Candidate` explicitly regenerates the isolated Spa driving scene at the requested cell size, then builds the diagnostic player. Choose both labels together:

```sh
SPA_CELL_SIZE=400 TRACK_VARIANT=split-400 \
/Applications/Unity/Hub/Editor/2021.3.45f2/Unity.app/Contents/MacOS/Unity \
  -forgetProjectPath -batchmode -projectPath "$PWD" -buildTarget StandaloneOSX \
  -executeMethod TrackPerformanceBuild.Candidate -quit \
  -logFile "$PWD/PerformanceResults/split-400-build.log"
```

Launch one owned player at a time, with `-track silverstone`, `-track le-mans` or `-track spa`; use `-trackReport` for the absolute JSON destination and `-logFile` for its log. The executable's actual name comes from the app's `CFBundleExecutable`. Set `-screen-width 1280 -screen-height 720 -screen-fullscreen 0`. Run no competing build or browser harness during sampling. Leave system settings and other tasks' Editors alone. Repeat Silverstone at the end to quantify drift.

Each circuit has twelve equally spaced on-track viewpoints, derived from the reference recording or Spa's geometry guide. Three passes use two seconds warm-up and three seconds measurement per view, after an untimed traversal. Screenshot readback settles outside measurement. Each run has a 300-second / 120,000-frame ceiling; use an external 330-second process deadline and terminate only the owned player on failure. No automatic retries. Frame capture includes wall frame time, CPU/GPU timings where available, draws, batches, SetPass calls, submitted triangles/vertices, GC allocation and Unity allocated memory. Negative counters mean unavailable; a zero render-thread marker is not evidence of zero rendering work.

`python3 Tools/TrackPerformance/summarize.py <raw.json> [...]` validates completion, counters, resolution and quality, and writes summary JSON and per-capture CSV. FPS weights viewpoints equally; reported frame percentiles pool frames. Shader/shadow passes and the shared car are included in triangle counts. Complete driving, mirrors, HUD, post effects, multiplayer and VR are outside this test.

Run focused EditMode tests with `-forgetProjectPath -batchmode -noaudio`, muted project output and filters `SpaGraphicsOptimizationTests;SpaSceneTests;SpaDrivingTests;SpaSurfaceTests`. `TrackSourceParity` is a local snapshot check used in the original investigation, not a production dependency. Source geometry archives are unchanged, so their restoration suite is not a new performance release gate.

For exported figures, install `requirements.txt` in an isolated virtual environment. `plot.py --output <png> <summary.json> [...]` creates PNG/SVG comparison charts; `report.py` assembles the recorded five-stage investigation and matched player screenshots into `PerformanceResults/report.html`. The original investigation is dated 29 November 2026 and uses the evidence directory structure in those scripts.

Production changes belong in `Assets/Locations/Spa/Editor/SpaGraphicsOptimization.cs`, its tests, the Spa scene rebuild call and the generated `Spatial Graphics/` assets. Integrate the tool into the latest main scene rather than replacing newer authoring with a frozen scene file. Do not transfer the diagnostic sources/scenes, muted audio/player settings, cached Library, evidence apps or virtual environment into a production release. Use the repository's scoped validation and release authorization separately.

The comparison also includes Nordschleife using its authored autopilot reference.
Run selected tracks serially with `run.py --app <benchmark.app> --output <new-folder>
--tracks silverstone spa le-mans nordschleife`; optional `--measure` accepts the website
measurement script. Each track has a 330-second process deadline and owns its child
process group. Existing raw reports are never overwritten. Summaries retain elapsed
time for isolated missing-counter frames and disclose their count; more than three
or 0.01% missing frames reject the run.
