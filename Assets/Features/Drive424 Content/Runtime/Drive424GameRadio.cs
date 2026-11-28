using System;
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
        int previous = -1, sent, pressFrame = -1;
        float next, expires;
        bool focused, sawPress, rawP;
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
            if (keyboard != null && Enum.TryParse(key.ToString(), out UnityEngine.InputSystem.Key inputKey))
                return keyboard[inputKey].isPressed;
            #endif
            return UnityInput.GetKey(key);
        }

        #if ENABLE_INPUT_SYSTEM
        void ReadEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (!(device is Keyboard keyboard) || (inputEvent.type != StateEvent.Type && inputEvent.type != DeltaStateEvent.Type)) return;
            if (!keyboard.pKey.ReadValueFromEvent(inputEvent, out float value)) return;
            bool held = value > .5f;
            if (held && !rawP && focused) sawPress = true;
            rawP = held;
        }
        #endif

        static bool PressedP()
        {
            #if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Keyboard.current != null) return UnityEngine.InputSystem.Keyboard.current.pKey.wasPressedThisFrame;
            #endif
            return UnityInput.GetKeyDown(UnityKey.P);
        }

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
            int state = !focused || suppressed || modifier ? 2 : Key(UnityKey.P) ? 1 : 0;
            bool pressed = sawPress || PressedP(); sawPress = false;
            if (pressed && pressFrame != Time.frameCount) {
                pressFrame = Time.frameCount;
                // Preserve a tap whose down/up both arrive between rendered frames.
                if (state == 0 && previous == 0) { Send(1); Send(0); return; }
            }
            if (state != previous || Time.realtimeSinceStartup >= next) Send(state);
        }

        void Send(int state)
        {
            if (socket == null) return;
            try
            {
                Buffer.BlockCopy(BitConverter.GetBytes(++sequence), 0, packet, 36, 4);
                packet[40] = (byte)state;
                double at = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
                Buffer.BlockCopy(BitConverter.GetBytes(at), 0, packet, 41, 8);
                socket.Send(packet, packet.Length);
                sent++; previous = state; next = Time.realtimeSinceStartup + .25f;
            }
            catch (SocketException) { Destroy(gameObject); }
            catch (ObjectDisposedException) { Destroy(gameObject); }
        }

        void OnApplicationFocus(bool value) { focused = value; if (!value) Send(2); }
        void OnApplicationPause(bool value) { if (value) Send(2); }
        void OnDestroy()
        {
            #if ENABLE_INPUT_SYSTEM
            UnityEngine.InputSystem.InputSystem.onEvent -= ReadEvent;
            #endif
            Send(2); socket?.Close(); socket = null; Connected = false;
        }
    }
}
