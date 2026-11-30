> **Security notice — clones taken between 2026-09-15 and 2026-09-21**
>
> Commits pushed to this repository during that window contained a malicious VS Code auto-run task. If you cloned, pulled or forked in that period, please check your copy and re-clone: see [#96](https://github.com/PERRINN/project-424-unity/issues/96). Current forks are unaffected.

# PERRINN 424 Simulation
Simulation of the PERRINN 424 electric hypercar in Unity using Vehicle Physics Pro.

[More information on 424 Simulation](https://discover.perrinn.com/424/424-unity-simulation)

## Videos

A couple of laps in Nordschleife:

[![Vehicle Physics Pro simulating PERRINN 424 in Nordschleife](https://img.youtube.com/vi/mwIE3rJ9SHk/maxresdefault.jpg)](https://youtu.be/mwIE3rJ9SHk)

One of the first tests in Monza:

[First test of new tire model in electric LMP1 racing car](https://www.youtube.com/watch?v=OMoQGtA3gCs)

## Requirements

- Unity 2021.3 LTS (the project uses **Unity 2021.3.45**)

## How to set up and open the project in Unity

1. Clone the repository to your computer.
2. Add the repository folder to Unity Hub: Projects > Open > Add project from disk, select the folder with the repository.
3. Click the newly added project in the list

NOTE: Don't copy the repository folder to an existing Unity project. The simulation won't likely work.

### Temporary test and build projects

Keep only the main `project-424-unity` checkout in Unity Hub. Launch every disposable test, diagnostic or build copy directly with the Editor executable and include `-forgetProjectPath` on every invocation, including interactive previews and retries. This prevents Unity from saving the copy in launcher/Hub history; `-batchmode` alone does not express this requirement. Do not add temporary copies through Hub or pass `-useHub`/`-hubIPC` to their launches. `Tools/Drive424Release/build.py` includes the history-suppression flag automatically. Existing history entries still need to be removed separately; removing an entry does not delete the project files.

Unity documents the option in its [test command-line reference](https://docs.unity.cn/Packages/com.unity.test-framework@1.1/manual/reference-command-line.html#forgetprojectpath).

## How to run the PERRINN 424 hypercar in autopilot

1. Open the scene "Scenes/424 Nordschleife Scene".
2. Play the scene. The car is at the starting point.
3. Press **Q** to enable the autopilot.

Press **C** to cycle Cockpit, Follow, Physics and TV (the former F1–F6 direct shortcuts are removed); press **T** to cycle desktop telemetry. Select **Menu** in the upper right or press **M** to open the desktop menu, then select **Driving guide** for setup steps and keyboard shortcuts. The cockpit HUD shows the rear-view feed. The desktop and VR lap lists show the live clock, the three most recent laps and an ideal lap from the best valid sectors of completed laps. In either view, open **Menu → Lap times** for the full session history and sector splits.

**Menu → Car setup** provides the same generated parameter pages on monitor and in VR. **Apply** updates the running car immediately, including while driving; **Apply & Save** applies first, then confirms an account save through the paired Drive 424 browser connection. Performance or paint changes invalidate the current timed lap; audio-only changes preserve it. **Car setup → Audio → Simulation volume** controls game audio from 0–100% in 5% steps, defaulting to 100%, independently of browser Radio. Apply changes the current drive; Apply & Save remembers the volume for the paired account. The website uses the same generated Audio definition. Saved volume requires a compatible protocol-4 launcher/player or Editor connection. Acceleration and braking each have independent slip target (5–20%, 1% steps) and slip authority (0%, 25%, 50%, 75%, 100%) controls, defaulting to 10%/100%. Braking controls regenerative torque, including lift-off, without altering hydraulic braking. **Car setup → Assign buttons**, beside Revert to default, switches the plus/minus controls into assignment targets. Badges show existing bindings; Confirm and Clear assignment save locally through the existing input-settings file. App-wide conflicts name the existing action and block confirmation. UI controllers whose raw button indices cannot be safely correlated are reserved as a device and excluded from setup-button detection, so menu interaction cannot replace the selected binding; wheel and keyboard inputs remain available. Assignments leave the car-setup draft unchanged. Keyboard assignment retains the first new key press until the next menu update, including a key released between rendered frames; closing the dialog discards pending input. Settings also includes Look left/Look right beside the driver inputs. Each new press uses the parameter step and limits, applies to the running car and invalidates the current lap; saving remains explicit. If saving fails, the setup stays applied and the menu reports the save failure. The live HUD lists actual differences below the driver gaps. Shared definitions, generation and browser-save behavior are owned by [client-web’s setup documentation](https://github.com/PERRINN/client-web#common-commands).

Follow and Physics share one stored orbit around the car's configured look-at point. Position comes only from that pivot plus pan and orbit-distance offsets. The orbit frame follows the current rendered car rotation, removing only suspension pitch/roll reconstructed in car coordinates from the existing front/rear ride-height and roll channels used by aerodynamics. Existing probe spacing is used, with no extra raycasts. Slip uses the aero model’s exposed `yawAngle` directly (`vehicle.speedAngle`, zero below 1 m/s), applied around the corrected frame. Invalid/missing ground samples retain the last car-local correction; before a valid sample, or on camera-only targets without those channels, the frame is fixed to the car. No world-up plane is retained. Follow shows the normal car; Physics adds transparency and wheel gizmos. Physics retains the configured wheel overlays only on the driving camera, excluding mirror and reflection passes. Temporary body materials are shared by source material, and leaving Physics restores the prior materials, shadows, object activation and wheel-gizmo state. The orbit is retained through Cockpit/TV visits. One exponential filter applies a 150 ms time constant to the car reference’s vertical position, pitch and roll. User zoom, rotate and pan offsets are applied afterward without filtering, including while simulation time is paused. This filter uses scaled simulation time (`Time.deltaTime`), independently of VPP’s camera/input time mode, preserving its response relative to the car when playback speed changes. Yaw responds immediately by removing rotational lag around track-relative up. Lateral and longitudinal position respond immediately; positional lag is retained only along the corrected track plane’s up axis, independently of the user’s orbit/view direction. First entry, mode re-entry, target changes and resets snap to the desired pose rather than easing from another camera or an old position. There are no physics-reference offsets or auto-aim compensation. The initial framing uses 80% of the former Follow's authored distance and height. Existing mouse controls and the slower proportional zoom remain; minimum inspection distance is 0.5 m. Desktop settings live under **Desktop orbit movement** on CameraController. VR keeps its existing headset attachment. `SharedOrbitCameraTests` and `Drive424PhysicsCameraTests` cover the orbit model, shared state, lifecycle and visual restoration; camera feel remains an Editor acceptance check.

In the game, **Menu → Display** offers **Auto / Monitor / VR**. Auto retains headset detection at launch; Monitor skips VR startup even with a headset connected. The choice is remembered locally on this computer and takes effect after closing and relaunching Drive 424, without interrupting the current drive. VR remains supported on Windows.

In desktop Editor Play Mode, **Menu → Connect to PERRINN** opens the existing browser account handoff for Nordschleife, Silverstone and Le Mans. Stop the car before connecting, approve **Connect Unity Editor** in the browser, then return to Play Mode. This attaches the live session, driver appearance/saved setup and scoped recording access for **Replay** without an installer. The same menu button cancels a pending invitation or disconnects. Leaving Play Mode, changing the car/circuit or reloading scripts clears the owned connection and restores the previous background-execution setting. This does not attach official lap posting or the native launcher's setup-save mailbox; experimental Editor laps remain outside official publication. The matching website source must be deployed to deliver replay access; older diagnostic connections retain their existing handoff.

## Circuit altitude calibration

Driving scenes save a circuit-specific conversion from Unity Y to metres above sea level. Geometry and replay/map coordinates stay fixed. The current anchors, sources and model uncertainties are in [circuit-altitudes.json](Assets/Scripts/Aerodynamics/circuit-altitudes.json). The in-game **Aerodynamics** page, `Altitude` telemetry and `AirDensity` use the same centre-of-mass altitude and atmosphere calculation. `PositionY` remains local world height. Standard-atmosphere temperature settings are unchanged.

Le Mans, Goodwood, Silverstone and Spa use physics revision 15 for the changed density calibration; Nordschleife retains revision 14. The Nordschleife model's minimum agrees with the published 320 m, while its maximum remains about 7 m below the published 620 m. Goodwood's model climb differs from the registered LiDAR by about 0.9 m. These model-profile differences are retained, not hidden by moving geometry. Run `CircuitAltitudeTests` muted in a disposable project; `Perrinn424.EditorTools.CircuitAltitudeReport.Run` generates the road-surface before/after comparison.

## Aerodynamic tow

Active physics cars automatically contribute a straight, tapered wake through `Perrinn424Aerodynamics`. Its centreline strength decays exponentially with a 0.75 s time constant. Wake age is approximated by dividing bumper gap by the lead car’s planar speed, with a smooth taper to zero between 4 and 4.5 s. The wake also fades sideways, vertically and below 25 m/s; no wake is generated at or below 10 m/s. Overlapping wakes combine with diminishing returns, bounded at 20% drag reduction, 7.5% front downforce loss and 5% rear loss. These are initial tuning values in `AeroWake.cs`, not measured 424 wake data. Existing force telemetry includes the effect; `WakeStrength` exposes its runtime strength. Single-car aerodynamics remain unchanged.

The registry supports at most 32 active cars (an excess car is excluded with a warning), with no per-step scene searches, allocations or extra network messages. Pair and Editor clones use their existing 250 ms freshness checks; invalid sources fade out over a 0.2 s response time, and disabling a car clears its wake state. The model does not simulate wake curvature, turbulence, or benefits to the leading car. EditMode filter `AeroWakeTests` covers geometry, multiple wakes, lifecycle and Play Mode force integration; run the affected `Drive424PairTests` and `Drive424InputCloneTests` alongside it. Real two-client driving and calibration remain separate acceptance checks.

## Goodwood

Open `Assets/Scenes/424 Goodwood Scene.unity` in Unity 2021.3.45f2. The 424 waits behind the Festival of Speed start beam. Press **Q** or use **Menu → Autopilot** to drive with the saved 32.416-second recording. Autopilot disengages at the finish. Crossing it uphill starts timing. Two intermediate beams give three splits, and the finish adds the run to the existing lap table. Bring the car to a stop beyond the finish beam. The shared race transition fades the view to black and steering force feedback to zero, holds the 424 behind the start beam, then fades both back in. Initial entry, full reset and each return use a 15-second countdown, with the same final five red lights, tones and green as a race start on desktop and in VR. The car stays held until green, when a held accelerator launches immediately. The solo countdown continues while the driving menu is open. Goodwood uses the Le Mans asphalt and grass materials and the standard transponder rule for invalidating off-track runs.

The local `Assets/Locations/Goodwood/Geometry/` folder holds Gunnar333's 2017 preview geometry and textures plus Environment Agency LiDAR terrain infill. Retain it with its Unity metadata when moving the scene to another authorized build workspace. The track assets are excluded from Git. Sources are [Gunnar333 v1.13](https://www.patreon.com/gunnar_333/posts/goodwood-of-2017-173277676) and the [Environment Agency 1 m DTM](https://www.data.gov.uk/dataset/01b3ee39-da3f-47b6-83da-dc98e73a461f/lidar-composite-digital-terrain-model-dtm-1m), Open Government Licence. © Environment Agency copyright and/or database right 2022. All rights reserved.

The native Goodwood preview is for solo drives. Its signed selection belongs to the approved local connection and is reacquired when reconnecting. PERRINN admins can post eligible runs to the Goodwood standings. The fastest accepted compatible run becomes the driving reference. Goodwood uses manual driving with the reference delta. Build explicitly with `build.py --track goodwood --refresh-layout` when the local geometry is present. The regular release catalog and default preparation continue to select the established circuits.

## Spa-Francorchamps

Open `Assets/Scenes/424 Spa Scene.unity` for manual driving with the shared 424, three-sector timing, separate race grid and normal pre-chicane staging position. Geometry restores from committed archives. See [Spa authoring and validation](docs/spa-unity-2021.md). The fixed TV camera rig is included; performance optimization is separate follow-up work.

## Le Mans

Open `Assets/Scenes/424 Le Mans Scene.unity` in Unity 2021.3.45f2. Geometry restores automatically from the committed lossless archives. Manual driving, the shared master autopilot, timing and map are described in [Le Mans](docs/le-mans-unity-2021.md).

## Silverstone

Open `Assets/Scenes/424 Silverstone Scene.unity` and press Play. Use **Q** for autopilot or the normal driving inputs. The circuit uses the current shared 424 car, a Silverstone reference lap, three-sector timing and its own minimap. Nordschleife remains the default build scene; Silverstone is included as a disabled Build Settings entry.

[Silverstone integration and validation](docs/silverstone.md)

Drive 424 packages Nordschleife and Silverstone as downloadable content for a shared Mac/Windows base. [Release builds, setup and validation](Tools/Drive424Release/README.md).

## How to drive the 424

1. Open one of the scenes in the Scenes folder and Play it.
2. Steer with **← / →**, accelerate with **↑** and brake with **↓** in desktop or VR.
3. Open **Menu → Settings → Controls & Inputs** to assign controls. A connected device takes priority for each assigned driving control. The arrow keys take over for controls whose device disconnects, and the saved assignments resume when it reconnects.
4. The car starts in **D** (drive), with the startup brake applied until either pedal is pressed beyond 10%.
5. Drive!

**P** is reserved for **PERRINN Radio** on the website. With a compatible base and launcher, game radio automatically connects through the Drive 424 browser page to its selected chat: tap to toggle, hold for at least 600 ms for push-to-talk. Physical input state and timestamps preserve tap/hold duration across rendered-frame stalls; the relay buffers at most sixteen edges and cancels on overflow or focus/device loss. A held key must be released before control resumes after cancellation. Enabling key control, launching and exiting the simulation preserve an existing microphone state. Losing the game connection releases only an unfinished held press; a latched microphone stays open under the ordinary Radio account/connection rules. The page retains a muted microphone source only while game control is enabled. No audio enters Unity. Key control is memory-only, limited to the owned process and original twenty-minute local approval, with no automatic renewal or reopening. **Pit limiter** is assignable through Settings; Le Mans automatic pit detection remains unchanged. The single-page Keyboard guide combines loaded and saved key assignments, groups keys sharing an action and marks reserved controls with small locks. Consecutive unassigned keys share compact Available rows in plain muted text. Each used key has its own square raised keycap, including keys sharing an action. Entries read down each column. Arrow keys navigate menus as well as providing the default driving controls. A, D, S, W and F7 have no built-in action and remain available for user assignments. The Editor crash-contact test uses its on-screen model selector. F1–F6, I and R have no built-in action; use C for camera cycling and the menus for input settings. Space confirms a focused menu selection and no longer hides the HUD. Tab has no built-in navigation handler and is available unless assigned to an action.

With the Kalman speed estimator active, the 424 controls each axle independently in forward gear. During launch, drive power is reduced when equivalent wheel surface speed exceeds 50 km/h. For acceleration target `s` expressed as a fraction, the wheel-speed target is `max(50 km/h, estimated vehicle speed × (1+s))`. The power PID uses speed error normalized by `max(estimated vehicle speed, 50 km/h ÷ (1+s))`; at the default 10%, handover occurs at about 45.5 km/h. Regen reduces electric braking below the negative configured braking target and remains inactive below 1 m/s. Each direction has independent authority; zero disables that direction, while 100% retains the original controller gains and full power-cut capability. Gains, derivative filtering and estimation stay common. Unavailable or stale speed estimates disable both controls. The Slip Control telemetry page records live acceleration/braking targets and authority alongside axle power traces. Its positive slip target is nominal and does not describe the low-speed launch envelope.
On the mini dash, the left amber bar indicates the front axle and the right indicates the rear. They flash faster as the cut grows and stay lit at a full cut. The white DRS bar stays centred.

The two front-axle track probes are positioned 3 m apart (1.5 m either side of the car centreline) at vehicle enable, including existing downloaded car bundles. Leaving the legal road with both front track probes immediately caps pack discharge power at 200 kW and both axle torque limits at 25% of the current setup (unrestrictedPowerFront/Rear: 900 → 225 kW at defaults). The track penalty builds at twice the time off track, with a two-second minimum and eight-second maximum. It counts down only after either probe returns to legal road. Another excursion holds any unserved track time without shortening it; spawning off track does not trigger a penalty. On a live race grid, the car remains pinned with the startup brake through settling, reveal and the first four red lights. When the fifth red appears, normal pedal input is enabled; the startup brake remains until either pedal exceeds 10%, and throttle can then launch the car before green. Planar movement beyond 5 cm latches a false start, ignoring suspension settling and small solver noise. The same power and torque restriction applies immediately for a false start; its assessment grows at twice the time from first movement to green, with the same 2–8-second bounds, then counts down from green. An earliest launch in the maximum three-second window gives approximately six seconds under this unchanged rule; eight seconds remains the shared ceiling. Stopping or returning to the place does not erase it. Track and false-start penalties retain independent timers; the shared power and torque restriction lasts until both are served, without shortening either penalty. A cancelled start clears its pending false-start assessment, retaining track time and any penalty already assessed at green. The mini dash reuses the amber horizontal bar and shows TRACK LIMITS or FALSE START and its remaining time for the longer active restriction in place of the lap delta. Its full width represents eight seconds: it grows during assessment and shrinks while served. Speed, gear and DRS remain visible. The restriction is local to each car and never writes its saved torque map; setup changes during a penalty retain the restriction. Normal power and torque return when both timers expire or penalty detection is disabled. Regenerative and hydraulic braking retain their normal maps; pit, segment, reverse and lift-and-coast speed limits remain independent.

Body contact, including barriers, other cars and non-blocking Le Mans markers, is recorded for lap eligibility but never starts or refreshes the powertrain penalty. All detected body contact still makes a lap ineligible for leaderboard posting.
Two red strips on the rear-wing endplate trailing edges and a 150 × 50 mm recessed centre crash-box lamp flash together at 4 Hz (125 ms on, 125 ms off) while the track restriction is active. The lights and controller belong to the shared base car prefab; the flash phase pauses with the simulation. Outside a track restriction, all three lamps show steady red when processed brake input exceeds the controller's brake-pressure threshold (normally 3%). The track warning flash takes priority over braking.
The convex body collider follows the chamfered Onshape `collider body` solid. Its lower face is at Onshape Z = 125 mm to provide additional kerb clearance.
Stricter track-segment and reverse restrictions remain effective. The countdown pauses with
the simulation, and the normal display returns when it expires.

The shared driving menu definition gives VR and display **Menu** the same actions in the same order. Both offer Back to driving, Autopilot on/off, Hatch & headrest off/on,
Reset simulation, Settings, Driving guide, Lap times when available, and Exit driving. Escape goes back one level: cancel the current assignment or nested page first, return to Menu from a page, then return to driving. Leaving Controls & Inputs saves through the existing local settings flow.
Opening the driving menu or settings keeps physics running at the current speed on desktop and in VR. Shared multiplayer connections lock simulation to 1×, including menus and reconnection; solo driving and the single-car Editor echo retain their time controls. In VR, all pages stay fixed relative to the cockpit Menu button
as you turn or move your head. The menu and settings follow the car's pitch and roll,
including when it is on its roof, so they remain upright relative to the cockpit.
VR also offers Re-center VR headset position.
While autopilot is on and the VR menu is closed, a vertical camera column beside Menu offers Cockpit,
Follow, Physics and TV through the same controller pointer.
Taking control returns to the cockpit. The shared camera cycle keeps a single
Physics view from behind the car, on every circuit. In Physics view, the Onshape body is
50% opaque, with its original clear glass; wheels, brakes, suspension and configured
wheel gizmos keep their existing appearance. Physics view does not override the wheel
force-vector settings. Leaving Physics restores the original body materials and shadows. The first fully
tracked headset pose centers the view at the driver eye each session, without
reapplying centering during normal head movement or tracking recovery. Recenter
runs once when selecting Re-center VR headset position or pressing H, using the
current comfortable position and heading. Holding or releasing H does not repeat it.
Only heading is recentered; head tilt remains natural and the world stays level.
Desktop and VR share the same controls layout and saved assignments. Settings returns to the menu, and input settings are opened from the menu. Exit driving asks for confirmation. One click removes both the hatch
and headrest; the next restores both. Removal is available below 5 km/h; driving
remains available and both parts refit automatically at 5 km/h.
Reset simulation closes the menu, fades the view and steering force feedback down, reloads the circuit from the start while covered, then fades both back in. Desktop/VR menus and Backspace share this procedure in the Editor and packaged player. Existing driving connections transfer within their current expiry and packet limits. Resetting on the grid retains the connection and assigned place; the replacement car rejoins through the normal transition if it is ready by the five-second cutoff, otherwise it waits for the next grid. Free driving retains its startup brake and fresh-pedal behavior; Goodwood holds through its 15-second start sequence. New live race times mark the fifth red light. One server-selected 0.2–3-second hold follows before green, shared by all compatible drivers and replay bots. Lights in… targets the fifth red; numeric copy disappears when the first red lights, four seconds before it. Five reds illuminate one second apart, then hold silently until green. Grids form 30 seconds before the scheduled fifth red and accept authorized late arrivals until five seconds before it. Existing schedules without a random delay retain their original green time and grid deadlines. Assigned places stay fixed; older players skip new random starts. Releasing this behavior requires the matching relay/worker, website and rebuilt native bases.
On monitors, **Backspace** is the existing Restart Simulation shortcut.

**Menu → Settings → Special tests → Race starts** shows the shared Drive 424 session schedule on monitor and in VR. Admins can add five-minute start slots at least ninety seconds away and remove upcoming starts, using the same server checks and schedule as the website. Times use the computer’s local day and short time format, with the current local time at the top right. The editor initially selects the first eligible unoccupied slot; a confirmed addition selects the next available five-minute slot. Earlier/later controls skip occupied slots, and failed or unconfirmed additions retain the selected draft. The list updates only while this page is open; action feedback stays in its Add/Remove button. Failed or uncertain changes are never resubmitted automatically. Joining a live session is required; rebuilt players and the matching relay/backend enable this menu.

**Menu → Session** on monitor and in VR lets an admitted driver leave for solo driving and rejoin on the current circuit, without restarting the player. Leaving clears traffic and race holds and restores time scaling and solo autopilot; it stays solo until explicit Join, including after Reset simulation. Joining restores normal time and the existing multiplayer restrictions. The page shows aggregate car counts by circuit, refreshed only while open. Controls retain the original driving permission's expiry and rejoin limits; a solo fallback launch without that permission needs a new Drive from the website. Track switching is not included. Rebuilt native bases and the compatible recovery endpoint must be released together; [client-web's session contract](https://github.com/PERRINN/client-web/blob/master/data-model.md#drive-424-live-session) owns backend authority and work bounds.

The left HUD keeps one session-status line visible above traffic: **Driving solo**, **Joining session…**, **Session connected**, **Reconnecting…** or **Session disconnected**. Connected remains visible without other drivers and returns after recovery; disconnection remains visible after recovery ends. Reconnection suppresses numeric traffic gaps. Desktop and VR share this display; the single-car Editor echo remains solo. Installed players need a rebuilt base.

Multiplayer Drive 424 sessions show relative times below the driver’s lap list on the left, with Menu on the right, on monitors and in VR. It refreshes at 1 Hz and has two slots ahead (negative seconds) and two behind (positive seconds). Paired sessions supply one opponent. Gaps estimate separation at the shared reference lap's pace, including the finish-line crossing; they are not arrival predictions or race positions. Registered cars remain listed when a gap is unavailable (—) or updates briefly stop (…). Unknown gaps retain their previous row where possible without implying a current order. The list reports Gap unavailable or Waiting for updates; the existing five-second peer timeout removes disconnected cars. Projection accepts positions within 15 m of the reference line, retaining 3D nearest-segment and ambiguity checks. The compatible website/launcher supplies the other paired account's name and thumbnail once at launch, with initials if a photo cannot load. This requires rebuilt native software and the corresponding website release; monitor/headset placement acceptance is still pending.

### Recorded multiplayer playback

Desktop **Menu → Replay** leaves the live session and opens the selected UTC day's recordings within the last ninety days. Click a driver in the existing relative-position list to follow that car; the cyan name marker identifies the current car. Seeking retains the selected recorded car by its stable identity, even if its seat or roster order changes. If it is absent, use an available fallback and restore the preferred car when it returns. Use Play/Pause, ten-second back/forward, or click anywhere across the activity bars, progress track and time labels. A yellow dot on the single progress track and a compact, edge-clamped time tooltip preview the exact seek target throughout that area; the red dot keeps showing the current playback position. Seeking keeps the chosen time in recording gaps; Play resumes at the next recorded segment. Subtle ticks mark confirmed race starts in new recordings; hover identifies the event and its exact time. Older recordings have no start markers. The decorative activity bars show recorded proximity and never capture clicks. Up to 180 medium-width bars evenly partition the visible window, covering ten-minute bins for the whole day and approximately two seconds at the closest zoom. The first and last bars retain the same width and spacing as the others. A compact daily activity overview loads before replay frames; existing hourly metadata progressively refines it. This requires the matching recording-service update; older servers retain hourly loading. Hover anywhere over the activity, progress and tick labels shows the exact UTC time; clicking anywhere in that area seeks without snapping to activity bins. Ordinary drag anywhere across that full height selects a zoom range without seeking. Zoom ranges use already-loaded metadata from a whole day down to five minutes; wheel/trackpad scrolling does not zoom. Double-click anywhere in the timeline restores the full day. Escape dismisses the hover preview. Keep a single timeline with no separate day-context strip. The selected hour and minute load before the rest of the day’s metadata, which fills in serially without resetting the zoom. Photo/Physics keeps its shared camera orbit, zoom and pan when switching replay cars. The cockpit HUD and mini dash show recorded speed, gear and pedals; unrecorded historical telemetry uses dashes. Physics and TV views follow the selected simulated car; TV also retargets the circuit’s broadcast director and retains its authored lenses. The FPS readout uses the normal HUD’s one-second average, including while paused or loading. Exit restores solo driving and the original camera. Recorded car contact is disabled; the existing clone model still supplies track and suspension physics. Cloud storage, read scope and request limits are defined in the web repository's [recorded-session contract](https://github.com/PERRINN/client-web/blob/master/data-model.md#recorded-session-replay).

### Local multiplayer replay proof (Editor only)

In desktop Play Mode, open **PERRINN 424 → Simulation → Local multiplayer replay proof**, select **Detect driving car**, and join a normal multiplayer session with another car. **Record 60 seconds** captures your actual outgoing snapshots and the first available peer's accepted, clock-synchronized snapshots. **Stop and save** finishes early; otherwise recording stops after 60 seconds. Files use anonymous car numbers and are saved under `Application.persistentDataPath/LocalMultiplayerReplays`; the window shows the exact path. No cloud recording or upload is added.

Select **Menu → Session → Leave session**, stop your source car, keep the same circuit at normal simulation speed, and press **Play** in the replay window. Follow **Your car** or **Other car** through the existing desktop camera modes. **Open recording…** loads a saved file. **Stop replay**, closing the window, leaving Play Mode, changing the car/circuit/speed, or joining multiplayer releases replay clones and restores the camera. Closing a window while recording discards that unfinished capture. Capture/loading is capped at 60 seconds, 2,600 samples and 4 MiB; playback drains at most twelve samples per Editor update and stops on a stall over 250 ms. Replay cars retain the shared clone physics and track contact, with contact against the source and each other disabled. This normal-speed proof has no seeking, pause, VR or installed-player UI; replay physics does not guarantee the original local suspension/contact outcomes. Focused tests: `Drive424LocalReplayTests`, alongside the existing clone prediction/detail/camera and pair timing suites. Real two-driver capture and visual driving acceptance remain interactive checks.

## Triples or multi-monitor settings

After building the project, launch the executable with these command-line options:

    -screen-width 5760 -screen-height 1080 -screen-fullscreen 0 -popupwindow

Change the values according to the combined resolution of your displays.

## Development guidelines

The **PERRINN 424** Editor menu groups project tools into **Simulation** (physics clone experiment and driver preview), **Telemetry** (live connection, pairing, imports and diagnostics), **Content** (exports and layouts), **Circuits** (Le Mans/Silverstone tools), and **Development** (car validation, collisions and HUD authoring).

Writing code and components for the Project 424 should follow these rules:

#### Code

Code should follow the conventions of the Unity API:

- Namespace, class, methods, properties, etc.
- Naming and case as in the Unity API.

#### Components

Components must support the same operations supported by built-in Unity components without issues, including:

- Enable / disable in runtime.
- Instance / destroy in runtime.
- Instance / destroy prefabs using the component.
- Modify the public properties in the inspector in runtime.
- Modify the public properties from other scripts, both in editor and runtime (use public fields instead of serializable private fields for the properties available in the inspector)
- Hot script reload (use OnEnable/Ondisable instead of Start/Awake/OnDestroy unless it's specifically justified)
