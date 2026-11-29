# Spa-Francorchamps

Open `Assets/Scenes/424 Spa Scene.unity`. The scene uses the shared current 424 car for manual driving. Its normal staging position is approximately 550 m before the control line, on the approach before the final chicane's braking zone. Race starts use a separate grid anchor. There is no supplied compatible Spa driving recording, so autopilot and reference deltas remain unavailable until a reference is recorded and accepted through the existing workflow.

## Timing and grid

The [FIA 2026 Belgian Grand Prix circuit map, version 4](https://www.fia.com/system/files/decision-document/2026_belgian_grand_prix_-_competition_notes_-_circuit_map_pit_lane_drawing_emergency_exits_map_and_red_zone.pdf) defines a 7,004 m centreline, a 2,254 m first sector and a 2,820 m second sector. The authored intermediate planes are therefore at chainages 2,254 m and 5,074 m. The control plane is aligned with the model's checker paint. The race-start anchor follows the model's separate start-line paint, approximately 124 m after the control plane.

`Assets/Locations/Spa/circuit-layout.json` records the source and authored poses. Its gates are positional estimates: official chainages are mapped onto the approximately 7,013 m centreline derived from the supplied road mesh. They are not a surveyed FIA timing-system export. `centreline.json` is a geometry guide, without recorded lap times or speed samples.

The ten-car grid preserves the shared Team policy: 6.8 m between columns and 14 m between consecutive places. It does not reproduce Formula 1's tighter painted grid spacing. All ten positions and their full car footprints are checked against the legal-road mesh, and retain the shared collision/clearance and capacity safeguards. Timing still requires the normal ordered sectors and a complete lap; repeated control-line crossings cannot produce a completed lap.

## Surfaces and graphics

The supplied physics model contributes 89 mesh colliders, including 58 legal-road sections. The shared two-front-probe track-limit detector is bound to `Spa Physics` with the `1ROAD_` prefix. Kerbs, runoff and pit surfaces do not satisfy this detector. Its existing restriction and recovery behavior is unchanged.

Solid materials use opaque rendering. Tree cards, open fencing and painted overlays retain their appropriate cutouts; glass retains blending. Texture alpha on solid source materials is not treated as a transparency mask. The missing paved island beside the Les Combes approach is filled visually using the existing road/runoff collision surface, without adding or modifying colliders. `SpaSurfacePatch` owns that repair.

The source FBX files restore losslessly from [Tools/SpaGeometry](../Tools/SpaGeometry/README.md), including their original importer GUIDs. Keep that folder in disposable build copies. All scene materials map explicitly to the retained PNG textures.

## TV cameras

TV mode uses 18 fixed 18° shots, with separate Eau Rouge/Raidillon views, two Kemmel positions and coverage of the main corner complexes. Cameras remain fixed in world space and use 4–20 m of local ground clearance. The existing `SilverstoneBroadcastDirector` selects ordered sections with a four-second minimum ordinary shot hold and eight metres of boundary hysteresis. Its bounded tracking and TV-only evaluation are unchanged.

`Spa TV Centreline.asset` contains geometry positions only and is bound solely to the TV director; it is not an autopilot or performance recording. `SpaTvCameraTools` authors the prefab, and scene rebuilds install that saved prefab. This first pass still needs a full Editor drive to tune framing, heights, cut timing and bridge/barrier sightlines.

## Authoring and validation

**PERRINN 424 → Circuits → Spa → Rebuild Spa driving scene** recreates the scene from the shared car and supplied models. Atmospheric calibration comes from `CircuitAltitudeTools` and the shared `Assets/Scripts/Aerodynamics/circuit-altitudes.json` authority; rebuilding the scene does not invent a separate altitude calibration.

Focused EditMode filters are `SpaSceneTests`, `SpaDrivingTests`, `SpaSurfaceTests`, `SpaGeometryTests` and `SpaTvCameraTests`. They cover road contacts, manual acceleration, timing order, grid footprints, track-limit restriction/recovery, opaque surfaces, the visual repair, lossless model restoration and preservation of local source edits. Run disposable Editors with `-forgetProjectPath -noaudio` and muted test output.

Performance optimization remains separate work; the scene retains unsplit source graphics. No performance acceptance claim follows from these functional tests.
