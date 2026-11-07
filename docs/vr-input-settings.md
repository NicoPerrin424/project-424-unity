# VR input settings

In VR, **Settings** appears below and to the right of the driver's forward view.
Select **Controls & Inputs** to assign steering, throttle, brake, gear up/down and
lift & coast. Each assignment opens its calibration panel with **Confirm**,
**Restart** and **Cancel** controls. Confirm becomes available once a control has
been detected (and an analog control has a usable range).

- Move the mouse to position the visible VR arrow; press and release the left
  mouse button on a control to select it.
- After 2.5 seconds without mouse movement or a held mouse button, the pointer
  returns to head gaze. Hold the reticle over a button for 1.25 seconds, until its
  ring fills, to select it. Look away from the buttons between selections.
- Wheel range, force feedback and damping have **− / +** buttons usable with
  either pointer. No slider dragging or keyboard is required.
- Select **Save & back to driving** to save to the existing `InputSetup.json`.
  The settings and bindings are shared with the desktop UI; **I** also opens the
  VR panel while a headset is active.
- A dismissible setup hint appears when there is no saved configuration.

Settings and calibration pause the simulation and suspend wheel force feedback.
Closing the menu restores the previous simulation speed and force feedback state.
Failed saves are reported in the VR Settings menu so the user can retry. Focus
loss cancels mouse presses and dwell progress. Disabling VR, switching cameras or
unloading the UI closes/saves the setup and restores the OS cursor state.

## Integration

`InputSetupHandler` installs `VRInputSettings` at runtime in existing driving
scenes. The VR view clones the existing input UI and reuses its setup, device
detection, calibration and persistence code. It has its own readable world-space
layout; the desktop prefab is not restyled. The view is anchored to the camera
rig rather than the tracked head, so looking toward a button does not move it
away. It is repositioned in front of the driver when Settings opens.

The VR pointer tests button rectangles directly in world space and blocks the
desktop EventSystem from processing the VR UI a second time. Only the frontmost
page accepts input. Dwell requires looking away after activation, including when
a detection dialog appears under the reticle. Input mapping providers do not
need mouse buttons enabled for UI interaction.

This changes player scripts: ship a rebuilt Windows player/installer, alongside
its matching content, rather than updating scene bundles alone.

## Validation

Run the Unity 2021 EditMode test filter `Perrinn424VrSettingsTests`. It tests mouse
press/release handling and dwell transitions, then drives the actual setup and
calibration components with a simulated input device. The integration check
covers modal blocking, steering/pedal/button assignments, restart/cancel,
dwell-based wheel-range adjustment, saved bindings and settings, reload,
desktop fallback and state restoration. It also captures the rendered launcher,
controls and steering dialog under the OS temporary directory in
`drive424-vr-settings-review`.

Before distributing the Windows build, verify on the intended headset and wheel:
readability in both eyes, mouse capture/return after Alt-Tab, head-gaze reach,
all wheel/pedal endpoints and button bindings, force feedback restoration, and
bindings surviving a simulation restart. Editor tests do not replace this
hardware check.
