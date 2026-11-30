#if !ENABLE_LEGACY_INPUT_MANAGER
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace VersionCompatibility
{
    // Keep physical keyboard state independently of the currently selected input device
    // and later polling snapshots. Mouse, gamepad and XR input keep their existing paths.
    internal static class UnityKeyboardInput
    {
        const int KeyCount = (int)Key.OEM5 + 1;
        const int MaxKeyboards = 32;
        sealed class State
        {
            public readonly bool[] known = new bool[KeyCount], held = new bool[KeyCount], blocked = new bool[KeyCount];
            public readonly int[] down = new int[KeyCount], up = new int[KeyCount];
            public double time = double.NegativeInfinity;
            public State() { for (int i = 0; i < KeyCount; i++) down[i] = up[i] = -1; }
            public void Cancel()
            {
                for (int i = 0; i < KeyCount; i++) {
                    blocked[i] |= held[i]; held[i] = false; down[i] = up[i] = -1;
                }
            }
        }
        static readonly Dictionary<Keyboard, State> states = new Dictionary<Keyboard, State>();
        static bool focused;
        static int events, acceptedEvents, ignoredFocusEvents, handledEvents, staleEvents, resets;

        static bool PlayerFocused
        {
            get {
                // XR can become focused after startup without another desktop-window
                // focus event. Sample the current player state, retaining cancellation
                // and neutral-release handling on a real focus loss.
                bool current = Application.isEditor || Application.isFocused;
                if (current != focused) FocusChanged(current);
                return current;
            }
        }

        static void Count(ref int value) { if (value < 1000000) value++; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void Initialize()
        {
            states.Clear(); focused = Application.isEditor || Application.isFocused;
            events = acceptedEvents = ignoredFocusEvents = handledEvents = staleEvents = resets = 0;
            InputSystem.onEvent -= ReadEvent; InputSystem.onEvent += ReadEvent;
            InputSystem.onDeviceChange -= DeviceChanged; InputSystem.onDeviceChange += DeviceChanged;
            Application.focusChanged -= FocusChanged; Application.focusChanged += FocusChanged;
        }

        static void FocusChanged(bool value)
        {
            focused = value;
            if (!value) foreach (var state in states.Values) state.Cancel();
        }

        static void DeviceChanged(InputDevice device, InputDeviceChange change)
        {
            if (!(device is Keyboard keyboard)) return;
            if (change == InputDeviceChange.Removed) states.Remove(keyboard);
            else if (change == InputDeviceChange.Disabled || change == InputDeviceChange.Disconnected
                || change == InputDeviceChange.SoftReset || change == InputDeviceChange.HardReset) {
                Count(ref resets);
                if (states.TryGetValue(keyboard, out var state)) state.Cancel();
            }
        }

        static void ReadEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (!(device is Keyboard keyboard)
                || (inputEvent.type != StateEvent.Type && inputEvent.type != DeltaStateEvent.Type)) return;
            Count(ref events);
            if (inputEvent.handled) { Count(ref handledEvents); return; }
            if (!keyboard.enabled || InputState.currentUpdateType == InputUpdateType.Editor) return;
            if (!states.TryGetValue(keyboard, out var state)) {
                if (states.Count >= MaxKeyboards) return;
                state = new State(); states.Add(keyboard, state);
            }
            if (inputEvent.time < state.time) { Count(ref staleEvents); return; }
            Count(ref acceptedEvents);
            bool hasFocus = PlayerFocused;
            if (!hasFocus) Count(ref ignoredFocusEvents);
            state.time = inputEvent.time;
            foreach (var key in keyboard.allKeys) {
                int index = (int)key.keyCode;
                if (index >= KeyCount || !key.ReadValueFromEvent(inputEvent, out float value)) continue;
                bool held = value > .5f;
                state.known[index] = true;
                if (!held) state.blocked[index] = false;
                if (!hasFocus) { state.blocked[index] |= held; continue; }
                if (state.blocked[index] || held == state.held[index]) continue;
                state.held[index] = held;
                if (held) state.down[index] = Time.frameCount;
                else state.up[index] = Time.frameCount;
            }
        }

        // Until a device supplies an event, preserve normal polling (including test
        // and platform devices which change state directly). Once observed, only
        // its physical events/reset lifecycle may change that key's held state.
        internal static bool Read(Key key, int edge = 0)
        {
            if (!PlayerFocused || key == Key.None || (int)key >= KeyCount) return false;
            foreach (var device in InputSystem.devices) {
                if (!(device is Keyboard keyboard) || !keyboard.enabled) continue;
                int index = (int)key;
                if (states.TryGetValue(keyboard, out var state) && state.known[index]) {
                    if (edge == 0 ? state.held[index] : (edge > 0 ? state.down[index] : state.up[index]) == Time.frameCount) return true;
                } else {
                    var control = keyboard[key];
                    if (edge == 0 ? control.isPressed : edge > 0 ? control.wasPressedThisFrame : control.wasReleasedThisFrame) return true;
                }
            }
            return false;
        }

        internal static bool Any(int edge = 0)
        {
            if (!PlayerFocused) return false;
            foreach (var device in InputSystem.devices) {
                if (!(device is Keyboard keyboard) || !keyboard.enabled) continue;
                states.TryGetValue(keyboard, out var state);
                foreach (var key in keyboard.allKeys) {
                    int index = (int)key.keyCode;
                    if (index >= KeyCount) continue;
                    if (state != null && state.known[index]) {
                        if (edge == 0 ? state.held[index] : state.down[index] == Time.frameCount) return true;
                    } else if (edge == 0 ? key.isPressed : key.wasPressedThisFrame) return true;
                }
            }
            return false;
        }

        internal static void Describe(ref UnityInput.KeyboardDiagnostic status)
        {
            // Aggregate state only: no key identifiers, text, device names or event
            // timestamps. The existing VR report owns recording duration and size.
            status.available = true;
            status.cachedPlayerFocus = focused;
            status.stateEvents = events; status.acceptedEvents = acceptedEvents;
            status.ignoredFocusEvents = ignoredFocusEvents; status.handledEvents = handledEvents;
            status.staleEvents = staleEvents; status.deviceResets = resets;
            status.updateMode = InputSystem.settings.updateMode.ToString();
            int limit = Mathf.Min(32, InputSystem.devices.Count);
            status.deviceScanLimited = InputSystem.devices.Count > limit;
            for (int i = 0; i < limit; i++) {
                if (!(InputSystem.devices[i] is Keyboard keyboard)) continue;
                status.keyboards++;
                if (keyboard.enabled) status.enabledKeyboards++;
                states.TryGetValue(keyboard, out var state);
                foreach (var key in keyboard.allKeys) {
                    int index = (int)key.keyCode;
                    if (index >= KeyCount) continue;
                    if (keyboard.enabled && key.isPressed) status.polledHeldKeys++;
                    if (state == null) continue;
                    if (state.held[index]) status.retainedHeldKeys++;
                    if (state.blocked[index]) status.waitingForReleaseKeys++;
                }
            }
        }
    }
}
#endif
