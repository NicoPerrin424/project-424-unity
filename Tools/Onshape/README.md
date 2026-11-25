# Onshape assembly download

This Python 3.9+ utility inspects and downloads the public **For Unity simulation**
assembly from PERRINN 424 architecture. It uses the Python standard library.
The download and assembly-resolution utilities use the standard library. The
preparation step runs inside Blender 4.5 LTS, using Blender's bundled NumPy.

## Connect once on your own computer

1. In `cad.onshape.com`, open **My account → Developer → API keys** and create a
   key named `424 local importer`. Start with document read permission. If export
   returns HTTP 403, check the export endpoint's required scopes in Onshape's API
   Explorer before changing permissions.
2. From the repository root, run this in your own terminal:

   ```sh
   python3 Tools/Onshape/onshape.py configure
   ```

3. Paste the access key and secret into the hidden prompts. Neither is echoed.
   Do not paste credentials into chat, source files, or command-line arguments.

The credentials are stored as plaintext JSON at
`~/.config/perrinn424/onshape-credentials.json`, **outside the repository**, with
owner-only permissions (`0600`; containing directory `0700`). This is local file
storage, not encrypted storage. The tool refuses credential paths inside any Git
repository. To replace the keys, run `configure --replace`.

Only the importer code and these instructions belong in GitHub. An additional
ignore rule excludes `onshape-credentials*.json` if someone accidentally creates
a copy in the project. Do not force-add credential files.

## Inspect or download

```sh
python3 Tools/Onshape/onshape.py inspect
python3 Tools/Onshape/onshape.py download
```

`inspect` retrieves the assembly definition and prints component counts.
`download` also requests a medium-detail glTF export, waits for completion with
backoff, and downloads the result. The returned file is generally a ZIP containing
glTF and associated resources. ZIPs are left intact for inspection.

Each run writes a new folder under `Private/Onshape/`. The project's existing
`/Private/` ignore rule excludes these files from Git, and they are outside Unity's
`Assets` folder. Failed runs may leave an assembly snapshot but remove incomplete
downloads. The tool does not edit the source assembly or store exports in the
Onshape document (`storeInDocument=false`).

Optional arguments:

```sh
python3 Tools/Onshape/onshape.py download --resolution FINE --timeout 1800
python3 Tools/Onshape/onshape.py inspect --source 'https://cad.onshape.com/documents/DOCUMENT/w/WORKSPACE/e/ASSEMBLY'
```

Use a workspace or version URL without query parameters or fragments. Configuration
selection is not yet supported. The importer signs HTTPS requests to
`cad.onshape.com` and refuses redirects so authorization headers cannot be
forwarded to another host. If a download requires a redirect, it stops for a code
update rather than forwarding credentials. Raw server errors and authentication
headers are not logged.

The credential handling and download flow are tested offline. An authenticated
medium-detail export of the default assembly was also downloaded successfully on
5 November 2026. Actual credentials remain outside the repository.

## Prepare the visual model

The Onshape assembly glTF ZIP contains parts in their **native Part Studio
coordinates**, including repeated, coincident copies. Do not treat those files as
already assembled. The assembly snapshot contains the absolute occurrence
transforms needed to position the second rear-wing pillar and repeated actuators.

After downloading, resolve those instances (replace the example folder with the
actual download folder):

```sh
python3 Tools/Onshape/assembly_manifest.py Private/Onshape/20261105T144220Z-739531
```

The resolver matches native part names and, where names are ambiguous, cached
API bounding boxes. It refuses ambiguous matches and excludes suppressed/hidden
occurrences. There are 72 visible part occurrences in the reviewed snapshot.

Run the preparation script in Blender, from the repository root:

```sh
BLENDER_BIN='/path/to/Blender.app/Contents/MacOS/Blender'
"$BLENDER_BIN" --background --factory-startup --python-exit-code 1 \
  --python Tools/Onshape/prepare_model.py -- \
  --archive Private/Onshape/20261105T144220Z-739531/geometry-1.zip \
  --output Private/Onshape/Prepared --budget 125000
```

Use an installed Blender 4.5 LTS with NumPy available. Development copies of
Blender and its installer are no longer kept in this project.

The script applies absolute part placements, converts CAD X-rearward/Z-up to
Blender Y-rearward/Z-up, and creates two FBXs with approximately 125k/40k body
triangles. It keeps front and rear flaps separate, merges other parts by material,
and reports sampled source-vertex-to-simplified-surface errors. That sampling is
a diagnostic, not a guaranteed maximum surface deviation. It also generates two
512px repeating carbon maps with an approximately 4 mm tow width. The full-detail
Blender source remains under `Private`, outside Unity's automatic asset importer.

## Production assets

The approved model is installed in `Assets/424 Setups/PERRINN 424 base.prefab`.
Its GUID is unchanged, so the Nordschleife setup and other scenes using that
vehicle inherit it. Classic is the production livery; the Minimal/Race choices,
comparison cars/scenes, review scenery, and one-off review builders are removed.
The retained production assets live in `Assets/424 3D Model/Car Onshape 2026`:
body FBXs, `Body Panels` mesh subsets, production materials/carbon maps, and the
three steering-wheel maps plus material. Wheels and steering geometry remain the
original shared meshes. The new wheel has the approved small 2025 custom 424.

`Assets/Resources/424Branding` contains only the production shader, atlas and
Classic geometry at both LODs. `Artwork provenance.json` records the approved
2025 source artwork; duplicate source sheets are no longer imported by Unity.
The hatch's two materials at each LOD reuse triangles from the original body.
Both body LODs and runtime branding use the Vehicles layer, which the existing
ground-shadow projector excludes. This prevents false shadow patches on the car.

The driver eye is 1328 mm behind the front axle and 744 mm high. The retained
helmet/seat move 75 mm rearward and 24 mm up. The steering pivot moves about
79 mm rearward at the same 595 mm height. The mini dash moves 68.13 mm rearward
and 3.51 mm down. Local transform matrices preserve those positions at large
track world coordinates. The rear hinge closes at +24.1 degrees and opens at
0 degrees relative to the exported flap. The front flap retains its independent
angle and aerodynamic controller. K cycles through roof hatch off, then headrest
off with the hatch still off, then both back on. K works below 5 km/h using rigidbody
velocity, allowing small residual physics motion at a stop. At 5 km/h or above
(including reverse or sideways motion), both parts automatically restore and
removal through K or the public setters is blocked. Disabling the
controller also restores both parts. It is listed in the main shortcut
UI; H remains VR recenter.

Run **PERRINN 424 → Development → Car → Validate production car** in Unity 2021.3.45f2 after a model update.
It checks production prefab/scene references, both LODs, materials, vehicle layers,
eye position, flap hinges, hatch operation and Classic branding initialization.
The shared base retains existing physics/controller settings, colliders and wheel
meshes. Its 88 old body renderers, including inactive V2 graphics, are removed.
Parked V1 mockups are removed from the production Nordschleife, Tech Demo,
Sandbox and Dynisma Nordschleife scenes. Historical pre-existing source assets
and testbeds are outside this development cleanup.

Local current previews and validation reports are in `Private/Onshape/Production`.
The prior daylight rendering measurements are preserved there as a reference;
they do not measure Nordschleife driving or VR performance. Other development
players, galleries, CAD exports and tool downloads have been removed.

## Wheel geometry and materials

The single shared car is `Assets/424 Setups/PERRINN 424 base.prefab`. Existing
circuit wrappers reference it; they are not separate wheel implementations. The
user approved applying the new wheel visuals locally on 23 November 2026 and
is handling driving/performance tests. Only the shared base was rewritten;
track wrappers and scene assets were preserved. Review prefabs in
`Assets/424 Setups/Review/` remain comparison assets.

Seven CAD parts share eleven meshes across four corners. The close rim uses feature-preserving reduction of unquantized CAD geometry: all
11,303 native surface-boundary edges remain fixed, with normals interpolated only
within their original CAD surface. Its 29,290 triangles improve the exposed lip,
spokes and fillets; the 5,000-triangle distant rim is unchanged. Both levels are
closed manifolds with outward winding.
Other LOD0 parts retain their accepted geometry and sharp normals. LOD1 simplifies the rim, nut, disc
and bell; hub, caliper and barrel reuse their fine meshes. The CAD-only LOD
transition is 0.16 screen-relative height, without crossfade or culling. Tyres
remain outside those groups. Per corner, geometry is 54,170 triangles close or
26,872 at distance including the original 9,792-triangle tyre. LOD alternatives
do not add together. Upright visuals and six obsolete wheel duct/intake leaves
were removed (four front, two rear). The four new barrels are retained at both
LODs, inboard behind the brakes; charcoal replaces their nearly black finish.

The rim restores the original `Car V2/Materials/424_Rim.mat` Standard finish:
its albedo, white tint, metallic 1 and smoothness 0.55. The owned rim material is
an adapted copy; the source material is unchanged. Its old normal and occlusion
maps encode the previous mesh shape and distort the new rim, so new CAD normals
are used instead. UVs and tangents were transferred/generated without changing
surface positions or triangle counts. All eight rim renderers use the original
Simple reflection mode, BlendProbes lighting and explicit `Meshes/Reflection Probe
Ext` anchor. The hub/nut retain finish B colours but now use opaque Standard steel, explicit
depth writing and the same exterior lighting as the rim. Procedural machining
normal perturbation was removed. A solid part-ID render and centreline rays
confirm the visible centre is the solid hub face inside the annular nut, not an
engine-bay opening. The barrel, brake disc, caliper and disc bell now also use opaque Standard
materials and the same exterior lighting, retaining their previous colours,
metallic and smoothness. All 56 CAD renderers use this consistent setup across
both wheel LODs. Material state is Opaque, alpha 1, depth writing enabled; the
accepted rim and hub/nut finishes remain unchanged. Backups and
checks for the remaining parts are in
`Private/Onshape/Wheel-review-20261123/Brake-barrel-solid-shading`.
Scene/probe components and the accepted rim material stay unchanged. Eight diagnostic
captures are in `Private/Onshape/Wheel-review-20261123/Hub-nut-solid-shading`.
Material values and CAD provenance
are in `WheelReview/source.json`. Existing tyres, physics settings, steering,
spin anchors and retained component/anchor file IDs were checked during the
main Editor update. Caliper/barrel follow the hub; rim/hub/bell/disc/nut spin.
Right-side geometry reuses the same meshes with positive scale and local Z180.

The marked disposable-project tools under `WheelReview/` create candidates from
`-wheelParts`; they are intended for the frozen original baseline, before the
production wheel replacement. `Create` refuses existing output; `Optimize`
replaces owned review assets. Copy Editor tools into an Editor folder, runtime
harness/inventory outside it, into the disposable project; current materials use built-in Standard shading.
Do not copy a review car wholesale over a scene car: the geometry installer
preserves existing scene references. The local production update used a backed-up,
one-time main Editor installer under `Assets/Editor/WheelProductionUpdate20261123/`;
its request is consumed and it does not run again without a new explicit request.

The earlier bounded Mac comparison used four static views, three repeats,
five seconds warm-up and ten seconds sampling per view. Each run stops at
100,000 sampled frames or 260 seconds. Audio processing stays enabled with
output muted; driving, physics and networking are disabled identically. Launch
players with graphics enabled for screenshots. `-wheelInventory` takes one loaded
resource snapshot (20,000 objects per type maximum). CPU/native allocated memory,
resource footprint estimates, total process memory and resident VRAM are different
measures; asynchronous CPU/GPU counters are not additive.

Evidence under `Private/Onshape/Wheel-review-20261122/Unity-candidate/optimized`
precedes duct cleanup and final material selection and is not acceptance evidence
for this production finish. Material samples remain under the adjacent
`Material-samples` directory. Original production inputs, backups and the main
Editor save/reference receipt are in
`Private/Onshape/Wheel-review-20261123/Production-B`. The original-rim finish restoration and six matched original/new captures are in
`Original-rim-restored`. The earlier wheel-only reflection diagnostic captures are in the adjacent
`Wheel-reflection-fix` directory. Closed-rim diagnostics under unchanged Silverstone
lighting are in `Rim-repair`; the first 12,000-triangle rim had 333 open boundary edges
from preview quantization. The refined rim is 29,290/5,000 triangles. Matched before/after captures, topology
checks, source and the previous mesh are in `Rim-feature-refinement`. A static Silverstone graphics A/B against verified live production assets is in
`Production-checkout-performance`: Apple M2 Max/Metal, 1280×720, Fantastic/8× MSAA,
VSync off; six alternating runs with three captures per view. One local car plus
nine clone visuals improved from 193.5 to 215.1 FPS near and 191.9 to 210.5 FPS
at distance, with GPU time down 10–12% and draw calls down 19%. The close wheel
was essentially unchanged. Loaded texture footprint estimates fell from 808.2
to 480.0 MiB; tracked Unity allocations rose from 105.1 to 108.1 MiB. These
memory pools are not additive. Physics/network scripts were disabled equally;
full driving, Windows and VR remain separate acceptance checks. No commit, push or deployment was performed.

## Permanently hidden face removal

The production body received a conservative enclosure pass on 6 November 2026:

| Body LOD | Before | After | Removed |
| --- | ---: | ---: | ---: |
| LOD0 | 124,985 | 121,621 | 3,364 (2.69%) |
| LOD1 | 40,003 | 39,132 | 871 (2.18%) |

These counts include the CAD body's glass, hatch, headrest and flaps. Shared
wheels, steering, seat, helmet and runtime branding are outside this count and
were not modified. LODs are alternatives; their savings do not add together
for a single rendered car. Unused vertices were also removed from changed meshes.
The original FBXs remain as sources; production mechanical renderers now use
the optimized mesh subsets in `Body Panels`.

`remove_hidden_faces.py` only deletes a triangle when its complete surface is
strictly enclosed by a closed, consistently outward-wound opaque shell. It
checks all potentially intersecting shell triangles with separating axes and a
50 micrometre clearance. Vertex-only containment is insufficient for a triangle
bridging a concavity. UV/material seams are welded for topology discovery, but
the actual enclosure boundary uses the original vertex positions. Open shells,
contacting triangles, inward-wound shells and uncertain cases remain intact.
This is a conservative pass, not a claim that every hidden face has been found.

Glass, the removable hatch/headrest and both moving flaps are excluded as both
occluders and deletion targets. Any shell overlapping the protected cockpit
volume is excluded as an occluder. Therefore the pass does not depend on the
hatch/headrest being fitted, flap angles, opaque windows or a single fixed eye
position. Retained triangle positions, normals, tangents, UVs, material bindings
and mesh bounds are preserved.

The checked-in `hidden-faces-report.json` records per-mesh counts, source geometry
hashes, installed asset hashes and validation results. Validation compared the
exact retained triangles, then 5,768,992 first-hit ray pairs across both LODs,
including exterior/underside views and 27 cockpit positions. States cover fitted,
hatch removed, hatch and headrest removed, and both flaps absent as an additional
exposure check. Hit coverage matched, with a maximum hit-coordinate difference
below 0.002 mm. Ray comparisons supplement the enclosure certificate; finite
camera samples are never used as evidence for deleting a face.

For another model revision, use an isolated Unity project so the analysis does
not disturb an open production Editor. Copy the body directory with its `.meta`
files, the production base prefab, and `HiddenFaces.cs` into that project's
`Assets` (`HiddenFaces.cs` belongs in `Assets/Editor`). Unity can read the native
mesh references without the vehicle's runtime scripts. Do not resave that
prefab through the Inspector with missing scripts.

1. Run Unity's `-executeMethod HiddenFaces.Export -hiddenWork <absolute-work-dir>
   -hiddenPrefab <asset-path-to-copied-prefab>` to export both body LODs.
2. Install `requirements-hidden-faces.txt` in a temporary Python virtual
   environment. Run `python remove_hidden_faces.py <absolute-work-dir>`.
3. Run Unity's `-executeMethod HiddenFaces.Apply` with the same arguments. It
   verifies source hashes, saves compacted mesh subsets and changes only exact
   mesh reference strings in the isolated prefab. Original `.asset` GUIDs stay
   intact; optimized FBX subsets receive their own `.asset` GUIDs.
4. Run `python validate_hidden_faces.py <absolute-work-dir>`. It compares the
   original export against `after/`. Review `mesh-replacements.json` and copy
   only its changed mesh assets into production, including `.meta` files for
   newly created assets. Apply only the listed mesh-reference replacements to
   the current production prefab, then run production validation in Unity.

The utility requires unskinned, single-submesh body parts and refuses stale
source geometry. Use a fresh isolated copy for a new pass. Full geometry tests
run when the optional analysis dependencies are installed; the standard-library
importer tests remain runnable without them.

## Approved fine-twill carbon

Option A was selected on 6 November 2026. `Materials/CAD Carbon.mat` now uses the
1024px `CarbonFineTwill` albedo, normal and smoothness maps: fine 2x2 diagonal
twill with a satin finish. All ten CAD carbon renderer slots across both body
LODs (interior/dashboard, exterior, hatch and both flaps) reference this single
material. UV scale, tint, normal strength and smoothness are therefore identical
inside and outside. The retained `CAD Interior.mat` has the same settings for
compatibility. The original maps remain as source references.

Local approved samples and final installed-asset renders are in
`Private/Onshape/Carbon-options`. The mini dash retains its display assets.

## Approved race-used glass

Option C was selected on 6 November 2026. The existing `CAD Glass.mat` GUID is
retained, so the windscreen and both side windows share the treatment at both
LODs, including inherited track/demo cars. `CAD Race Glass.shader` uses the
built-in pipeline's Standard Specular lighting with premultiplied transparency,
dielectric reflections, neutral tint and faint additional surface opacity near
the perimeter. The inner and outer CAD skins already form closed panes; keep
backface culling enabled to render one skin from either side.

`GlassRaceWear.png` stores sparse dust, broken cleaning arcs and fine hairlines
in RGB. The shader projects these in FBX-local metres instead of the CAD's
disconnected face UVs, and attenuates them through the central sightline. The
512px linear mask uses clamping, mipmaps and trilinear filtering. No refraction,
normal distortion, realtime reflection cameras or runtime scripts are added.
Reflections use the scene's existing environment/probes.

Regenerate the mask deterministically with
`python3 Tools/Onshape/generate_glass_wear.py`. CAD reimports must retain the
local-metre axes and pane coordinates or update the shader's projection bounds.
Production validation checks both glass LOD bindings and the wear-mask import
settings. Local GPU review captures and reports are in
`Private/Onshape/Glass-review`; the controlled scene checks both side windows,
the windscreen, both LODs, exterior appearance and dusk transmission.

## Carbon dashboard shading repair

The driver-facing dashboard was reprocessed on 6 November 2026. The long diagonal
highlight came from incompatible corner normals on adjoining fascia triangles:
shared corner normals differed by up to 67 degrees across an otherwise flat face.
Adding more triangles alone would retain that lighting discontinuity.

Both `Carbon interior` LOD assets now use angle-weighted dashboard normals with a
35-degree crease threshold, blending across coincident UV seams while retaining
hard edges. Dashboard tangents were regenerated against the repaired normals.
Every triangle position and UV remains exact; all attributes outside the dashboard
component are unchanged. LOD0/LOD1 retain 22,758/6,258 interior triangles, with
27/25 extra vertices for the corrected normal splits. Asset GUIDs and bounds stay
unchanged. The interior carbon material has twice the weave repetition, normal
strength 0.10 and smoothness 0.32 for a finer satin finish. Exterior carbon and the
mini dash retain their existing assets.

The local `Private/Onshape/Dashboard-review` directory contains the original
assets, repair/review scripts, validation data and matching driver-eye Unity
renders. These are body-only material studies with fixed lighting, without the
track or instrument assemblies. Unity 2021.3 rendered the comparison; Unity
6000.6.7f1 passed the production-car validator for both prefabs and five scenes.
Regenerated CAD imports must preserve or reapply the dashboard normal repair.

## Side windows and compact HUD

The side windows retain the 30 mm raised lower edge and front boundary from
Onshape microversion `a14a666e9ecb2b082cb5666f`. The rear boundary follows the
original `f2e07ba5cf70636496158e6d` CAD curve: restored 33.8976 mm rearward along
the car, equivalent to the 25 mm gap between the parallel sloping rear edges.
The lower rear corner joins that curve to the retained raised sill.

`Perrinn424WindowRearEdge.Apply` restores the saved CAD rear-edge samples and
locally deforms the existing glass, black trim, painted and carbon surrounds at
both LODs. It preserves triangle/vertex counts, UVs, materials, source FBXs,
windscreen geometry, vehicle physics and driver-eye settings. Normals and
tangents follow the local deformation. The checked-in
`window-rear-edge-report.json` records source/result hashes and fold checks;
the operation refuses to reapply to subsequently edited meshes. Its initial CAD
inputs remain in `Private/Onshape/Window-HUD-review`; pass that folder with
`-windowCad` when using a disposable project.

The HUD housing remains 300 × 37.5 mm at its approved pose. Its 2048 × 256
render target contains a 1280 × 256 rear-camera area, with compact numeric
telemetry columns. The shared camera feed is 1200 × 240 (5:1), retaining its
vertical resolution, 30° vertical field of view, mirror flip and original roof
mount. The wider texture contains 67% more pixels; no additional camera pass,
mesh or material is added. Other displays of the shared feed retain its 5:1
proportions. The glass wear projection follows the restored side-pane bounds.

Use `Perrinn424HudSetup.WidenRearView` to update the existing saved HUD layout
without replacing its objects or telemetry references. The HUD and production-car
validators check its dimensions and bindings; `Perrinn424VisibilityTests` covers
the CAD cross-sections, raised sill, retained front edge, camera pose, text fit
and shared-feed proportions. Static desktop renders supplement these checks;
running-player frame time and headset readability remain acceptance checks.

## Lowered windscreen mask and livery brow

Onshape microversion `41c6fd5d4efad3099561c8f6` lowers the mask opening's top edge
and adjoining livery brow by 25 mm. Only the black-band component within each
interior carbon mesh and the two brow mesh bindings are replaced. Retained
interior triangles preserve every vertex attribute, including repaired dashboard
normals. The CAD `livery silver` part retains its existing `CAD Silver` material;
glass, white exterior, hatch, materials, source FBXs and physics are unchanged.

Use fine CAD tessellation before simplification, preserve source face normals,
and extrapolate carbon UVs across the extended band to avoid skin interference,
shading seams and pinched weave. [Geometry evidence](mask-livery-update-report.json)
records source/installed hashes, retained-geometry checks and sampled errors
(not guaranteed deviation limits). Added triangles are 318 at LOD0 and 192 at
LOD1, with no additional renderers or materials. Local scripts and exterior/
driver-eye captures live in `Private/Onshape/Mask-livery-reduction`. Production-car
validation passes in Unity 2021.3.45f2; driving/VR performance is not measured.

## Verification

### HUD display

The **VR display** Part Studio (`ca6052839b99dcb562cd443e`, reviewed at
microversion `a14a666e9ecb2b082cb5666f` on 6 November 2026) defines a 300 × 37.5 × 5 mm
panel with 5 mm corner radii. Its driver-facing surface centre in car-local Unity
coordinates is `(0, 0.855662151, -0.873384420)` metres, with X rotation
`-19.707100515°`. These are face-centre coordinates, not the old FBX origin.
The CAD reference decal is still 400 mm wide and is not the panel size.

`PERRINN 424 Nordschleife.prefab` uses the saved `Onshape HUD.prefab` and meshes.
The inherited Nordschleife, Tech Demo and Le Mans cars receive the update.
Its existing UI prefab/render target GUIDs are retained at 2048 × 256 pixels.
Throttle, brake and T Batt use fixed label/value/unit columns, with numeric values
only; the central camera keeps its existing 3:1 feed. The right column shows FPS,
Reference, Recorded and Current in that order. Each label shares one row with its
right-aligned value; Current shows the ideal lap (best-sector total). Delta and DRS
remain on the mini dash.

`OnboardHudDisplay` reads the existing telemetry channels and the track's
`LapTimer` best-sector data, resolving the active timer in the car's scene or the
only active timer in an additively loaded track scene. An ideal time appears only
after every sector has a time. Reference time and date come from the same car's Autopilot recording and
refresh when that recording changes. The date is shown in UTC as `yyyy-MM-dd`.
FPS uses the existing unscaled-time frame counter. Missing values display dashes.
No sample values are saved into the HUD.

In Unity 2021.3.45f2 and 6000.6.7f1, **PERRINN 424 → Development → HUD → Validate** checks mesh dimensions, face
placement, numeric alignment, data/camera/material bindings, inherited scenes
and complete/partial ideal lap formatting, plus reference-column order, alignment
and valid/missing metadata formatting, plus track timer resolution in each scene.
Isolated Nordschleife Play Mode checks
matched the three input/temperature readouts to live telemetry, checked live FPS,
changed and restored the reference recording, and verified every text field renders.
Play Mode regression checks use the actual track-owned timer and simulated gate
callbacks to complete two laps, checking partial sectors, the first complete lap,
improved best sectors, late timer availability and automatic display refresh.
All four detail rows render on one line. The reports and live HUD image are kept locally in
`Private/Onshape/HUD-review`. **PERRINN 424 → Development → HUD → Update from approved layout** regenerates
the saved assets from the reviewed dimensions and layout; it replaces custom
edits within that HUD UI. It does not change the mini dash or physics.


```sh
python3 -B -m unittest discover -s Tools/Onshape -p 'test_*.py'
```

The tests cover credential isolation, API/download handling and assembly instance
resolution. Future CAD imports still require preparing and reviewing panel,
hatch, material and branding mappings before replacing production geometry.
