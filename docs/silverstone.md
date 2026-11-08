# Silverstone

Open `Assets/Scenes/424 Silverstone Scene.unity` in Unity 2021.3.45f2.
Manual driving is the default; **Q** engages or disengages autopilot.
Nordschleife remains the first enabled Build Settings scene. Silverstone has a
disabled entry so adding it does not change the existing startup behavior.

The circuit assets and playable-scene configuration come from
`dev/silverstone-circuit` at `f0df7804`. The integration starts from master at
`fa81bc27`. The current shared 424 vehicle, Onshape body, HUD, VPP SDK, tire
settings, aero, mass and powertrain are retained. No vehicle or SDK assets change.

The playable scene keeps the circuit's collision and graphics meshes,
three-sector timing, camera positions, spawn and two no-DRS segments. Its shared
car instance has circuit-specific overrides. All timing and autopilot UI use the
Silverstone timer and recording. Obsolete additions to the former onboard HUD
are removed, and retained timetable widgets use three-sector rows. The current
roof-hatch/headrest shortcut hint is included in the Silverstone interface.
TV mode uses a stationary 28-camera circuit rig. It preserves the seven authored
Silverstone positions recovered from the May 4 camera-controller prefab and fills
missing coverage with 21 fixed positions authored from the existing reference.
Every reference point has a camera within 165 m. The shared Nordschleife rig and
runtime camera controller remain unchanged. `SilverstoneTvCameraTools.Repair`
rebinds this rig; explicit `Author` regenerates its bounded reference-based layout
(at most 48 cameras, 10,000 reference points and 2,880 visibility rays) in the Editor,
with no player-side reference scan.

The reference remains `2026-02-15 19.23.01 UTC 01.29.190 ideal_autopilot.asset`.
It was recorded with the older car. Compatibility laps with the current car do
not replace it or establish a newly recorded performance reference.

`TrackMapData.position` keeps its scalar serialized format and existing API.
The optional `positionOffset` supplies independent normalized X/Y coordinates;
zero preserves the scalar fallback. Silverstone uses `(0.6956, 0.612)`.
Nordschleife keeps its existing scalar asset. This extension matches the separate
Le Mans port's map contract.

The editor helper `Assets/Locations/Silverstone/Editor/SilverstoneCircuitTools.cs`
can repair the scene's bindings and create previews or a macOS validation build.
The circuit regression suite is `SilverstoneCircuitTests`; the existing
`Perrinn424.Utilities.Editor.Tests.LapTimeTableTests` covers lap-table behavior.
Run both through the Unity Test Runner using the Metal graphics backend on macOS.
Hardware streaming and telemetry-file output are disabled in driving tests only.
