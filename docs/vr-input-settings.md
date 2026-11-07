# VR input settings

In VR, **Settings** appears below and to the right of the driver's forward view.
The first action, **Reset headset position**, uses the same level guide as **H**:
point at the button and hold the controller trigger, sit in the desired driving
position and aim for **0°**, then release the trigger to recenter. The settings
panel and pointer hide during the hold; release works even when pointing away.
Settings returns in front of the driver and stays paused until **Back to driving**.
The mouse supports the same hold/release flow. **H** remains available.

Select **Controls & Inputs** to assign steering, throttle, brake, gear up/down and
lift & coast. Each assignment opens its calibration panel with **Confirm**,
**Restart** and **Cancel** controls. Confirm becomes available once a control has
been detected (and an analog control has a usable range).

- Move the mouse to position the visible VR arrow; press and release the left
  mouse button on a control to select it.
- Point either tracked controller at a control and press/release its trigger.
  After 2.5 seconds without mouse activity, controller pointing takes over.
  Head gaze and dwell selection are disabled. The aim marker and controller ray
  appear only over an interactive target; no gaze indicator remains while driving.
- Wheel range, force feedback and damping have **− / +** buttons usable with
  mouse or controllers. No slider dragging or keyboard is required.
- Select **Save & back to driving** to save to the existing `InputSetup.json`.
  The settings and bindings are shared with the desktop UI; **I** also opens the
  VR panel while a headset is active.
- A dismissible setup hint appears when there is no saved configuration.

Settings and calibration pause the simulation and suspend wheel force feedback.
Closing the menu restores the previous simulation speed and force feedback state.
Failed saves are reported in the VR Settings menu so the user can retry. Focus
loss, controller tracking loss and a pointer/hand change cancel pending presses
and recenter holds without saving a new pose. Disabling VR, switching cameras or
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
page accepts input. A release must match its original press target, except the
explicit recenter hold, which captures release independently of aim. Input mapping providers do not
need mouse buttons enabled for UI interaction.

This changes player scripts: ship a rebuilt Windows player/installer, alongside
its matching content, rather than updating scene bundles alone.

## Validation

Run the Unity 2021 EditMode test filters `Perrinn424VrSettingsTests` and
`Perrinn424VrRecenterTests`. They test explicit press/release handling, inactive
hover, controller tracking/hand transitions and recenter hold/cancellation, then drive the actual setup and
calibration components with a simulated input device. The integration check
covers modal blocking, steering/pedal/button assignments, restart/cancel,
explicit wheel-range adjustment, saved bindings and settings, reload,
desktop fallback and state restoration. It also captures the rendered launcher,
controls and steering dialog under the OS temporary directory in
`drive424-vr-settings-review`.

Before distributing the Windows build, verify on the intended headset and wheel:
readability in both eyes, mouse capture/return after Alt-Tab, both controller rays and trigger holds,
recenter release after looking away and tracking-loss cancellation,
all wheel/pedal endpoints and button bindings, force feedback restoration, and
bindings surviving a simulation restart. Editor tests do not replace this
hardware check.
