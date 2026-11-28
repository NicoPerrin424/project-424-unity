using System;
using System.Collections.Generic;
using System.Linq;
using VehiclePhysics.InputManagement;
using VersionCompatibility;

namespace Perrinn.Drive424
{
    // Loaded runtime and saved assignments only. No device scans, file reads or network work.
    public sealed class Drive424KeyboardInventory
    {
        public sealed class Entry
        {
            public UnityKey Key;
            public string Action;
            public bool Fixed;
        }
        public readonly List<Entry> Entries = new List<Entry>();
        public sealed class Row
        {
            public string Keys, Action;
            public string[] Keycaps;
            public bool Fixed, Available;
            public int Order;
        }
        public bool Unavailable { get; private set; }

        public Drive424KeyboardInventory()
        {
            var inventory = new Drive424InputBindings();
            Unavailable = inventory.InventoryError != null;
            foreach (var item in inventory.KeyboardReservations) Add(item.Key, item.Value, true);
            int count = 0;
            var manager = InputManager.instance;
            foreach (var user in manager.users)
                foreach (var action in user.actions)
                    foreach (var binding in action.bindings)
                    {
                        if (++count > 4096) { Unavailable = true; return; }
                        Binding(binding.deviceDefinition, binding.control, action.name);
                    }
            var mapping = manager.customizableMapping;
            if (mapping == null) return;
            if (mapping.bindings.Count > 4096 || mapping.devices.Count > 4096) { Unavailable = true; return; }
            foreach (var binding in mapping.bindings)
            {
                var device = new DeviceDefinition(); var control = new ControlDefinition();
                if (!mapping.ParseControl(binding.control, ref device, ref control)) { Unavailable = true; continue; }
                Binding(device, control, binding.action);
            }
        }
        void Binding(DeviceDefinition device, ControlDefinition control, string action)
        {
            if (!device.Match(StandardDeviceProvider.defaultDeviceDefinition) || control.type != ControlType.Binary) return;
            string name = Drive424InputBindings.ActionLabel(action);
            Add(StandardInputDevice.GetUnityKeyFromButton(control.id0), name + (control.dualBinary ? " +" : ""), false);
            if (control.dualBinary) Add(StandardInputDevice.GetUnityKeyFromButton(control.id1), name + " −", false);
        }
        void Add(UnityKey key, string action, bool fixedKey)
        {
            if (key == UnityKey.None || key >= UnityKey.Mouse0) return;
            if (Entries.Any(e => e.Key == key && e.Action == action && e.Fixed == fixedKey)) return;
            Entries.Add(new Entry { Key = key, Action = action, Fixed = fixedKey });
        }
        public Row[] Rows()
        {
            var rows = Entries.GroupBy(e => new { e.Action, e.Fixed }).Select(group => new Row {
                Keys = string.Join(" ", group.OrderBy(e => Order(e.Key)).Select(e => KeyName(e.Key)).Distinct()),
                Keycaps = group.OrderBy(e => Order(e.Key)).Select(e => KeyName(e.Key)).Distinct().ToArray(),
                Action = group.Key.Action, Fixed = group.Key.Fixed, Order = group.Min(e => Order(e.Key))
            }).ToList();
            // The view never builds thousands of objects for unusual or corrupt mappings.
            if (rows.Count > 256) { Unavailable = true; return rows.Take(256).ToArray(); }
            if (!Unavailable)
            {
                var free = new System.Collections.Generic.HashSet<UnityKey>(Enum.GetValues(typeof(UnityKey)).Cast<UnityKey>()
                    .Where(key => key != UnityKey.None && key < UnityKey.Mouse0 && !Entries.Any(e => e.Key == key)));
                void Family(UnityKey first, UnityKey last)
                {
                    for (int value = (int)first; value <= (int)last; value++)
                    {
                        if (!free.Remove((UnityKey)value)) continue;
                        int end = value;
                        while (end < (int)last && free.Remove((UnityKey)(end + 1))) end++;
                        string label = KeyName((UnityKey)value) + (end == value ? "" : "–" + KeyName((UnityKey)end));
                        rows.Add(new Row { Keys = label, Action = "Available", Available = true, Order = Order((UnityKey)value) });
                        value = end;
                    }
                }
                Family(UnityKey.A, UnityKey.Z); Family(UnityKey.Digit0, UnityKey.Digit9);
                Family(UnityKey.F1, UnityKey.F12); Family(UnityKey.Numpad0, UnityKey.Numpad9); Family(UnityKey.OEM1, UnityKey.OEM4);
                var numpad = free.Where(key => key.ToString().StartsWith("Numpad", StringComparison.Ordinal)).OrderBy(key => Order(key)).ToArray();
                if (numpad.Length > 0) {
                    rows.Add(new Row { Keys = "Num " + string.Join(" ", numpad.Select(key => KeyName(key).Replace("Num ", ""))), Action = "Available", Available = true, Order = Order(numpad[0]) });
                    free.ExceptWith(numpad);
                }
                var other = free.OrderBy(key => Order(key)).ToArray();
                for (int i = 0; i < other.Length; i += 4) rows.Add(new Row {
                    Keys = string.Join(" ", other.Skip(i).Take(4).Select(KeyName).Distinct()),
                    Action = "Available", Available = true, Order = Order(other[i])
                });
            }
            return rows.OrderBy(row => row.Order).ThenBy(row => row.Action).ToArray();
        }
        public static int Order(UnityKey key)
        {
            if (key >= UnityKey.A && key <= UnityKey.Z) return (int)key - (int)UnityKey.A;
            if (key >= UnityKey.Digit0 && key <= UnityKey.Digit9) return 100 + (int)key;
            if (key >= UnityKey.F1 && key <= UnityKey.F12) return 300 + (int)key;
            return 1000 + (int)key;
        }
        public static string KeyName(UnityKey key)
        {
            switch (key)
            {
                case UnityKey.LeftArrow: return "←"; case UnityKey.RightArrow: return "→";
                case UnityKey.UpArrow: return "↑"; case UnityKey.DownArrow: return "↓";
                case UnityKey.LeftShift: case UnityKey.RightShift: return "Shift";
                case UnityKey.LeftCtrl: case UnityKey.RightCtrl: return "Ctrl";
                case UnityKey.LeftAlt: case UnityKey.RightAlt: return "Alt";
                case UnityKey.Escape: return "Esc";
                case UnityKey.Minus: return "−"; case UnityKey.Equals: return "+";
                case UnityKey.Backquote: return "`"; case UnityKey.Quote: return "’";
                case UnityKey.Semicolon: return ";"; case UnityKey.Comma: return ","; case UnityKey.Period: return ".";
                case UnityKey.Slash: return "/"; case UnityKey.Backslash: return "\\";
                case UnityKey.LeftBracket: return "["; case UnityKey.RightBracket: return "]";
                case UnityKey.Insert: return "Ins"; case UnityKey.Delete: return "Del";
                case UnityKey.PageUp: return "PgUp"; case UnityKey.PageDown: return "PgDn";
                case UnityKey.CapsLock: return "Caps"; case UnityKey.PrintScreen: return "PrtSc";
                case UnityKey.ScrollLock: return "ScrLk";
                case UnityKey.LeftMeta: case UnityKey.RightMeta: return "Meta";
                case UnityKey.ContextMenu: return "Menu";
                case UnityKey.NumpadPlus: return "Num +"; case UnityKey.NumpadMinus: return "Num −";
                case UnityKey.NumpadMultiply: return "Num ×"; case UnityKey.NumpadDivide: return "Num ÷";
                case UnityKey.NumpadPeriod: return "Num ."; case UnityKey.NumpadEquals: return "Num =";
                case UnityKey.NumpadEnter: return "Num Enter";
                default: return key.ToString().Replace("Digit", "").Replace("Numpad", "Num ");
            }
        }
    }
}
