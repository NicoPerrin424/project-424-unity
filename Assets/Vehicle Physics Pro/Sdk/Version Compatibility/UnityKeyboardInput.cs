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

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void Initialize()
        {
            states.Clear(); focused = Application.isEditor || Application.isFocused;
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
                if (states.TryGetValue(keyboard, out var state)) state.Cancel();
            }
        }

        static void ReadEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (!(device is Keyboard keyboard) || !keyboard.enabled || inputEvent.handled
                || InputState.currentUpdateType == InputUpdateType.Editor
                || (inputEvent.type != StateEvent.Type && inputEvent.type != DeltaStateEvent.Type)) return;
            if (!states.TryGetValue(keyboard, out var state)) {
                if (states.Count >= MaxKeyboards) return;
                state = new State(); states.Add(keyboard, state);
            }
            if (inputEvent.time < state.time) return;
            state.time = inputEvent.time;
            foreach (var key in keyboard.allKeys) {
                int index = (int)key.keyCode;
                if (index >= KeyCount || !key.ReadValueFromEvent(inputEvent, out float value)) continue;
                bool held = value > .5f;
                state.known[index] = true;
                if (!held) state.blocked[index] = false;
                if (!focused) { state.blocked[index] |= held; continue; }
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
            if (!focused || key == Key.None || (int)key >= KeyCount) return false;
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
            if (!focused) return false;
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
    }
}
#endif
