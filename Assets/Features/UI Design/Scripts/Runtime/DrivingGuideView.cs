using System.Linq;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    internal sealed class DrivingGuideView
    {
        public const int Width = 820, Height = 660;
        public readonly RectTransform Root;
        public readonly Button Back;
        readonly DrivingMenuStyle style;
        readonly RectTransform content;
        readonly ScrollRect scroll;
        readonly Text heading;

        public DrivingGuideView(DrivingMenuStyle style, Transform parent, float x, float y, UnityAction back)
        {
            this.style = style;
            Root = DrivingMenuStyle.Rect(parent, "Driving guide", x, y, Width, Height);
            style.Fill(Root, DrivingMenuStyle.Background, true);
            heading = style.Label(Root, "Keyboard", 32, 19, 540, 48, 30, Color.white);
            Back = style.Button(Root, "Back to menu", 606, 22, 182, 46, back);
            style.Fill(DrivingMenuStyle.Rect(Root, "Header rule", 32, 82, 756, 1), DrivingMenuStyle.Line);
            var viewport = DrivingMenuStyle.Rect(Root, "All keyboard controls", 32, 96, 756, 486);
            style.Fill(viewport, Color.clear, true);
            viewport.gameObject.AddComponent<RectMask2D>();
            content = DrivingMenuStyle.Rect(viewport, "Assigned keys", 0, 0, 756, 486);
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.content = content; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 32;
            style.Fill(DrivingMenuStyle.Rect(Root, "Footer rule", 32, 602, 756, 1), DrivingMenuStyle.Line);
            style.Label(Root, "P · PERRINN Radio · Tap to toggle · Hold to talk", 32, 614, 756, 28, 18, DrivingMenuStyle.Muted);
        }

        public void Refresh()
        {
            foreach (Transform child in content) { child.gameObject.SetActive(false); Object.Destroy(child.gameObject); }
            var inventory = new Drive424KeyboardInventory();
            var groups = inventory.Rows();
            heading.text = inventory.Unavailable ? "Keyboard unavailable" : "Keyboard";
            heading.color = inventory.Unavailable ? new Color32(252, 165, 165, 255) : Color.white;

            const int columns = 3, capSize = 32, capGap = 4;
            int[] columnWidths = { 300, 228, 228 }, columnLefts = { 0, 300, 528 }, capsPerRow = { 4, 2, 2 };
            int rows = Mathf.CeilToInt(groups.Length / (float)columns);
            var heights = new int[columns];
            var tops = new int[groups.Length];
            for (int i = 0; i < groups.Length; i++) {
                int column = i / rows;
                tops[i] = heights[column];
                heights[column] += RowHeight(groups[i], capsPerRow[column]);
            }
            content.sizeDelta = new Vector2(756, Mathf.Max(486, heights.Max()));
            content.anchoredPosition = Vector2.zero;
            scroll.velocity = Vector2.zero;
            for (int i = 0; i < groups.Length; i++)
            {
                var group = groups[i];
                int column = i / rows, left = columnLefts[column], rowWidth = columnWidths[column] - 18;
                int top = tops[i], capColumns = capsPerRow[column], rowHeight = RowHeight(group, capColumns);
                string keys = group.Keys;
                int keyWidth = group.Available ? Mathf.Clamp(keys.Length * 9 + 8, 32, Mathf.Min(160, rowWidth - 76))
                    : Mathf.Min(capColumns, group.Keycaps.Length) * (capSize + capGap) - capGap;
                var row = DrivingMenuStyle.Rect(content, keys + " · " + group.Action, left, top, rowWidth, rowHeight);
                if (group.Available) {
                    KeyLabel(row, keys, 0, 2, keyWidth, 27, DrivingMenuStyle.Muted);
                } else {
                    for (int key = 0; key < group.Keycaps.Length; key++) {
                        string name = group.Keycaps[key];
                        var cap = DrivingMenuStyle.Rect(row, "Keycap · " + name, key % capColumns * (capSize + capGap), 2 + key / capColumns * 36, capSize, capSize);
                        style.Fill(cap, DrivingMenuStyle.ButtonColor);
                        var shadow = cap.gameObject.AddComponent<Shadow>();
                        shadow.effectColor = DrivingMenuStyle.Line; shadow.effectDistance = new Vector2(0,-2);
                        KeyLabel(cap, name == "Backspace" ? "Bksp" : name == "Num Enter" ? "Num\nEnt" : name, 0, 0, capSize, capSize, DrivingMenuStyle.Accent);
                    }
                }
                string action = group.Action.Replace("Steering / UI navigation", "Steering / menus").Replace("Throttle / UI navigation", "Throttle / menus")
                    .Replace("Brake / UI navigation", "Brake / menus").Replace("Shortcut modifier", "Modifier").Replace("UI confirm", "Confirm").Replace("UI cancel", "Back / cancel");
                var label = style.Label(row, action, keyWidth + 8, (rowHeight - 20) / 2f, rowWidth - keyWidth - (group.Fixed ? 24 : 8), 20, 15, group.Available ? DrivingMenuStyle.Muted : Color.white);
                label.gameObject.name = "Action";
                label.resizeTextForBestFit = true; label.resizeTextMinSize = 12; label.resizeTextMaxSize = 15;
                if (group.Fixed) Lock(row, rowWidth - 10, (rowHeight - 11) / 2f);
                style.Fill(DrivingMenuStyle.Rect(row, "Row rule", 0, rowHeight - 1, rowWidth, 1), DrivingMenuStyle.Line);
            }
        }

        static int RowHeight(Drive424KeyboardInventory.Row group, int capColumns) => group.Available ? 32 : Mathf.Max(1, Mathf.CeilToInt(group.Keycaps.Length / (float)capColumns)) * 36;

        void KeyLabel(Transform parent, string text, int x, int y, int width, int height, Color color)
        {
            var label = style.Label(parent, text, x, y, width, height, 15, color, FontStyle.Normal, TextAnchor.MiddleCenter);
            label.resizeTextForBestFit = true; label.resizeTextMinSize = 11; label.resizeTextMaxSize = 15;
        }

        void Lock(Transform parent, float x, float y)
        {
            var icon = DrivingMenuStyle.Rect(parent, "Cannot be reassigned", x, y, 8, 11);
            style.Fill(DrivingMenuStyle.Rect(icon, "Body", 0, 4, 8, 6), DrivingMenuStyle.Muted);
            style.Fill(DrivingMenuStyle.Rect(icon, "Shackle left", 1, 0, 1, 5), DrivingMenuStyle.Muted);
            style.Fill(DrivingMenuStyle.Rect(icon, "Shackle right", 6, 0, 1, 5), DrivingMenuStyle.Muted);
            style.Fill(DrivingMenuStyle.Rect(icon, "Shackle top", 1, 0, 6, 1), DrivingMenuStyle.Muted);
        }
    }
}
