# Le Mans on Unity 2021

Open this project with **Unity 2021.3.45f2**. The Le Mans port uses the official
PERRINN car, Vehicle Physics Pro SDK, input provider, camera controller, VR packages
and Built-in Render Pipeline. The project and package versions follow master.

## Open and drive

1. Open the project in Unity and let the initial import finish. The editor restores
   the Le Mans meshes automatically from the compressed files committed to Git.
   Git LFS and access to the source fork are not required.
2. Open `Assets/Scenes/424 Le Mans Scene.unity`.
3. Enter Play. The car starts stationary on the racing line about 500 metres
   before the finish, before both Ford chicanes. Manual driving is the default.
4. Press **Q** to toggle the original autopilot, **I** for input setup and **C**
   for camera modes. **P** toggles the Le Mans pit limiter through the official
   input compatibility API. Automatic pit detection uses the imported lane bounds.

The recorded reference is `Assets/Locations/Le Mans/Data/Le Mans_reference.asset`.
Autopilot and lap delta share the 2:56.225 leaderboard lap recorded on 16 November
2026 (8,812 samples at 50 Hz). Its verified source package SHA-256 is
`661aba99276f23940572b87e8331ccc86968ca06da5d2e25aae3c9fd6de14e6b`.
The map, three-sector timing, telemetry and autopilot are bound to the Le Mans
scene. Nordschleife-specific DRS, regeneration and speed-limit segments are cleared
on the Le Mans car instance; the shared vehicle prefab is unchanged.

The optional `LeMansAutopilotManager` has pit-exit/pit-in recordings and sequence
settings. Autonomous pit sequences are disabled by default. The base circuit lap
is the primary supported driving scenario; pit sequences need their own driving QA.

## Rebuild or build

**Perrinn 424 > Le Mans > Rebuild Scenes from Official Car** regenerates the
playable scene from the official Nordschleife scene and regenerates the standalone
location scene. It replaces the Le Mans scenes, including manual scene edits.
It is explicit and never runs automatically when opening the project.

**Perrinn 424 > Le Mans > Build Player for Current Platform** builds only the
Le Mans playable scene, under `Builds/LeMans/<platform>/`. Select the intended
desktop target in Build Settings and install its Unity 2021 build module first.
The project's default Nordschleife build entry remains first; Le Mans is an
additional disabled Build Settings entry for manual selection.

## Port scope

Source: `Mikeyno234/project-424-unity`, commit
`6cbff3af` (Unity 6000.6.7f1). Meshes, textures, surface materials, timing gates,
38 broadcast cameras and track scripts retain their source asset GUIDs. Fixed
broadcast cameras are siblings of the moving output controller, preserving their
authored world positions. Camera names and sector numbers follow the original TV
prefab identities, never child iteration order; the scene repair helper matches
those identities by their fixed positions. The
reference asset in Le Mans/Data retains its original GUID so saved scene and
scene-rebuild bindings use the same recording.

The scenes were rebuilt and saved by Unity 2021 rather than copied from Unity 6.
The port uses Unity 2021 physics, object-search and Cinemachine 2 APIs. The master autopilot and track-map implementations remain unchanged. Le Mans scripts use the existing `SelectReference` and `ToggleStatus` APIs; existing map-offset behavior is retained.
Large OBJ assets are stored losslessly in `Tools/LeMansGeometry/*.obj.gz` using
ordinary Git. The editor restores the committed OBJ bytes, GUIDs and importer
settings; generated OBJ files are ignored by Git, and their `.meta` files remain
tracked. The archives are all below GitHub's 100 MiB regular-file limit.

To restore missing files or verify existing meshes, use **Perrinn 424 > Le Mans >
Restore and Verify Geometry**. For CI, before a build, run Unity with
`-batchmode -quit -executeMethod Perrinn424.EditorTools.LeMansGeometry.Restore`.
Existing OBJ files with local edits are preserved and reported as errors. Back up
your edits before removing an OBJ to restore its committed version. To keep mesh
edits, run `python3 Tools/LeMansGeometry/pack.py` and commit the updated archives,
manifest and any changed importer `.meta` files together. Python is needed only
for repacking edited meshes, not for opening or building the project.

The Le Mans importer metadata is saved in Unity 2021 format, including the copies
embedded in the geometry manifest. Keep both copies synchronized when changing
model import settings; `GeometryManifestMatchesImportedMetadata` checks this after
Unity imports the models. Do not open this project with Unity 6, which can rewrite
the importer metadata again.

On a machine with uncommitted changes from an older version of this branch, close
Unity and stash those changes before pulling the metadata fix. Reopen with Unity
2021.3.45f2 and review any remaining changes before restoring the stash. Keep
intentional simulator settings from `ProjectSettings` separate from importer
metadata; Windows/VR configuration needs review on the driving machine.

Qualifying-film tools, synthetic combustion-engine audio/transmission, driver
animation changes and Unity 6 baked lighting are outside this circuit port.
The official vehicle's electric powertrain and graphics are retained.

Timing gate placement is documented in [le-mans-timing.md](le-mans-timing.md).

## Rendering

The fixed buildings model uses lossless 400 m graphics sections. Opaque/cutout
sections participate in the existing static-batching policy; transparent passes retain
the original bounds and sorting. All triangle attributes and materials are preserved.
The original renderer stays disabled for regeneration; colliders, timing and driving
objects are unchanged. Both scene rebuilds reapply this optimization with independent
generated mesh assets. `LeMansBuildingGraphicsTests` verifies geometry, rendering state
and rebuilding both scenes.

Fixed opaque and cutout environment meshes opt into static batching. Movable track-limit
markers, rigid bodies and transparent glass are excluded. A conservative material and
planarity check removes shadow casting only from upward-facing planar road surfaces;
they still receive shadows. Materials, scenery shadows and shared quality settings remain
unchanged. Batching trades additional mesh memory for lower rendering overhead.

Repeated opaque/cutout building faces are removed from the source OBJ; transparent and
opposite-facing faces remain. Preview replacement-source cleanup with
`python3 Tools/LeMansGeometry/remove_duplicate_building_faces.py`; use `--write` to apply,
then follow the geometry repacking workflow above. The tool rejects unsupported material
shaders and tangent-dependent material variants for separate review.

Both saved scenes disable one renderer in each of the twelve confirmed duplicate runoff
pairs. `LeMansGraphicsOptimisation` reapplies this policy during scene rebuilding, verifying
matching geometry, vertex attributes, materials, transforms and rendering state first.
Changed pairs stay visible and produce a warning. Their GameObjects and colliders remain.

## Validation

The `LeMans2021Tests` editor suite checks saved scene bindings, missing scripts,
physical road coverage along the reference, timing-plane intersections, pit-lane
bounds, map compatibility and a complete timed autopilot lap. Run it from Unity's
Test Runner or with Unity 2021:

```
Unity -batchmode -nographics -projectPath <project> -runTests \
  -testPlatform EditMode -testFilter LeMans2021Tests \
  -testResults <results.xml> -logFile <test.log>
```

The master integration passes 17 Le Mans/content-layout/car-settings tests, including a complete valid timed autopilot lap. Windows driving, wheel/VR hardware and optional pit sequences require their own platform checks.

For Drive 424, run `python3 Tools/Drive424Release/build.py --track le-mans` (add `--platform windows` for Windows). The release uses independent circuit geometry/textures and the shared car source. Additional track shaders can repack the car geometry bundle; unchanged textures and car settings retain their hashes. The manifest carries the exported lap competition definition; publication and competition registration use the shared release workflow. [Release operations](../Tools/Drive424Release/README.md) owns packaging and publication.
