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
off with the hatch still off, then both back on. It is listed in the main shortcut
UI; H remains VR recenter.

Run **PERRINN → Validate production car** in Unity 2021.3.45f2 after a model update.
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

## Verification

```sh
python3 -B -m unittest discover -s Tools/Onshape -p 'test_*.py'
```

The tests cover credential isolation, API/download handling and assembly instance
resolution. Future CAD imports still require preparing and reviewing panel,
hatch, material and branding mappings before replacing production geometry.
