using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
#endif
using VersionCompatibility;

namespace Perrinn.Drive424
{
    // Only P state crosses loopback. The browser owns permission, capture and transmission.
    public sealed class Drive424GameRadio : MonoBehaviour
    {
        UdpClient socket;
        byte[] packet;
        uint sequence;
        int previous = -1, sent;
        readonly Queue<(int state, double at)> edges = new Queue<(int, double)>();
        float next, expires;
        double pressTime, pressAt;
        bool focused, rawP, overflow, keyboardSeen, waitingForNeutral;
#if ENABLE_INPUT_SYSTEM
        Keyboard keyboardSource;
#else
        int legacyPressFrame = -1;
#endif
        public static bool Connected { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartBridge()
        {
            if (FindObjectOfType<Drive424GameRadio>()) return;
            string port = Environment.GetEnvironmentVariable("DRIVE424_RADIO_PORT");
            string key = Environment.GetEnvironmentVariable("DRIVE424_RADIO_KEY");
            if (!int.TryParse(port, out int number) || number < 1024 || number > 65535
                || key == null || !System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-f0-9]{64}$")) return;
            var host = new GameObject("Drive 424 game radio");
            DontDestroyOnLoad(host);
            var bridge = host.AddComponent<Drive424GameRadio>();
            try
            {
                bridge.packet = new byte[49];
                Array.Copy(new byte[] { 68, 52, 82, 49 }, bridge.packet, 4);
                for (int i = 0; i < 32; i++) bridge.packet[4 + i] = Convert.ToByte(key.Substring(i * 2, 2), 16);
                bridge.socket = new UdpClient();
                bridge.socket.Connect(IPAddress.Loopback, number);
                bridge.expires = Time.realtimeSinceStartup + 1200;
                bridge.focused = Application.isFocused;
                Connected = true;
                #if ENABLE_INPUT_SYSTEM
                UnityEngine.InputSystem.InputSystem.onEvent += bridge.ReadEvent;
                UnityEngine.InputSystem.InputSystem.onDeviceChange += bridge.ReadDeviceChange;
                #endif
            }
            catch (SocketException) { Destroy(host); }
            // Do not leave bridge credentials in the process environment across a restart.
            Environment.SetEnvironmentVariable("DRIVE424_RADIO_PORT", null);
            Environment.SetEnvironmentVariable("DRIVE424_RADIO_KEY", null);
        }

        static bool Key(UnityKey key)
        {
            #if ENABLE_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && !keyboard.enabled) return false;
            if (keyboard != null && Enum.TryParse(key.ToString(), out UnityEngine.InputSystem.Key inputKey))
                return keyboard[inputKey].isPressed;
            #endif
            return UnityInput.GetKey(key);
        }

        #if ENABLE_INPUT_SYSTEM
        void ReadEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (!(device is Keyboard keyboard) || !keyboard.enabled || (inputEvent.type != StateEvent.Type && inputEvent.type != DeltaStateEvent.Type)) return;
            if (!keyboard.pKey.ReadValueFromEvent(inputEvent, out float value)) return;
            keyboardSource = keyboard; keyboardSeen = true;
            bool held = value > .5f;
            if (!held) waitingForNeutral = false;
            if (held == rawP) return;
            rawP = held;
            if (held)
            {
                pressTime = inputEvent.time;
                pressAt = UtcMilliseconds() + (pressTime - InputState.currentTime) * 1000;
            }
            if (!focused || overflow || waitingForNeutral) return;
            // Preserve physical edges and their interval when rendering stalls.
            // The existing receiver accepts no more than sixteen queued edges.
            if (edges.Count >= 16) { edges.Clear(); overflow = true; return; }
            double at = pressAt + (inputEvent.time - pressTime) * 1000;
            edges.Enqueue((held ? 1 : 0, at));
        }
        void ReadDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device != keyboardSource || (change != InputDeviceChange.Removed && change != InputDeviceChange.Disconnected
                && change != InputDeviceChange.Disabled && change != InputDeviceChange.SoftReset && change != InputDeviceChange.HardReset)) return;
            keyboardSource = null; keyboardSeen = false; rawP = false;
            CancelInput();
        }
        #endif

        void Update()
        {
            if (socket == null) return;
            if (Time.realtimeSinceStartup >= expires || sent >= 144000) { Destroy(gameObject); return; }
            var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            bool editing = selected && selected.GetComponentInParent<InputField>();
            bool suppressed = Drive424InputBindings.Capturing || Drive424InputBindings.Editing || UnityInput.keyDownSuppressed || editing;
            bool modifier = Key(UnityKey.LeftShift) || Key(UnityKey.RightShift)
                || Key(UnityKey.LeftCtrl) || Key(UnityKey.RightCtrl)
                || Key(UnityKey.LeftAlt) || Key(UnityKey.RightAlt)
                || Key(UnityKey.LeftMeta) || Key(UnityKey.RightMeta);
            // Keep the received P state across Input System update contexts. A
            // second state-buffer read must not invent a release after an edge.
            int state = !focused || suppressed || modifier || waitingForNeutral ? 2 : (keyboardSeen ? rawP : Key(UnityKey.P)) ? 1 : 0;
            if (state == 2 || overflow)
            {
                edges.Clear(); overflow = false;
                if (previous != 2 || Time.realtimeSinceStartup >= next) Send(2);
                return;
            }
#if !ENABLE_INPUT_SYSTEM
            if (state == 0 && previous == 0 && UnityInput.GetKeyDown(UnityKey.P) && legacyPressFrame != Time.frameCount)
            {
                legacyPressFrame = Time.frameCount;
                Send(1); Send(0); return;
            }
#endif
            while (edges.Count > 0)
            {
                var edge = edges.Dequeue();
                Send(edge.state, edge.at);
            }
            if (state != previous || Time.realtimeSinceStartup >= next) Send(state);
        }

        static double UtcMilliseconds() => (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;

        void Send(int state, double? eventAt = null)
        {
            if (socket == null) return;
            if (sent >= 144000) { Destroy(gameObject); return; }
            try
            {
                Buffer.BlockCopy(BitConverter.GetBytes(++sequence), 0, packet, 36, 4);
                packet[40] = (byte)state;
                double at = eventAt ?? UtcMilliseconds();
                Buffer.BlockCopy(BitConverter.GetBytes(at), 0, packet, 41, 8);
                socket.Send(packet, packet.Length);
                sent++; previous = state; next = Time.realtimeSinceStartup + .25f;
            }
            catch (SocketException) { Destroy(gameObject); }
            catch (ObjectDisposedException) { Destroy(gameObject); }
        }

        void CancelInput()
        {
            edges.Clear(); overflow = false;
#if ENABLE_INPUT_SYSTEM
            waitingForNeutral = true;
#endif
            Send(2);
        }
        void OnApplicationFocus(bool value) { focused = value; if (!value) CancelInput(); }
        void OnApplicationPause(bool value) { if (value) CancelInput(); }
        void OnDestroy()
        {
            #if ENABLE_INPUT_SYSTEM
            UnityEngine.InputSystem.InputSystem.onEvent -= ReadEvent;
            UnityEngine.InputSystem.InputSystem.onDeviceChange -= ReadDeviceChange;
            #endif
            Send(2); socket?.Close(); socket = null; Connected = false;
        }
    }
}
