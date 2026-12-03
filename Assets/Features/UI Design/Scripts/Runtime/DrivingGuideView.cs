using System.Collections.Generic;
using System.Linq;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    internal sealed class DrivingGuideView
    {
        public const int Width = 920, Height = 656;
        public readonly RectTransform Root;
        public readonly Button Back;
        readonly DrivingMenuStyle style;
        readonly RectTransform viewport, content;
        readonly ScrollRect scroll;
        readonly Text heading;
        readonly bool isVr;
        readonly List<Graphic[]> rowGraphics = new List<Graphic[]>();
        readonly List<RectTransform> rowRects = new List<RectTransform>();
        float clippedScroll = float.NaN;
        int revision = -1;

        public DrivingGuideView(DrivingMenuStyle style, Transform parent, float x, float y, UnityAction back)
        {
            this.style = style;
            Root = DrivingMenuStyle.Rect(parent, "Keyboard list", x, y, Width, Height);
            var surface = style.Fill(Root, DrivingMenuStyle.Background, true);
            isVr = surface.material.shader.name == "PERRINN/VR Recenter Guide";
            heading = style.Label(Root, "Keyboard list", 32, 24, 600, 48, 30, Color.white);
            Back = DrivingMenuBackButton.Create(style, Root, back);
            viewport = DrivingMenuStyle.Rect(Root, "All keyboard controls", 32, 96, 808, 528);
            style.Fill(viewport, DrivingMenuStyle.Background, true);
            if (!isVr) viewport.gameObject.AddComponent<RectMask2D>();
            content = DrivingMenuStyle.Rect(viewport, "Assigned keys", 0, 0, 808, 528);
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.content = content; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 80;
            style.Button(Root, "↑", 856, 96, 48, 60, () => Move(-300));
            style.Button(Root, "↓", 856, 564, 48, 60, () => Move(300));
        }
        public void Refresh()
        {
            var inventory = new Drive424KeyboardInventory();
            var rows = inventory.Rows().SelectMany(row => row.Available || row.Keycaps.Length <= 4 ? new[] { row }
                : Enumerable.Range(0, (row.Keycaps.Length + 3) / 4).Select(part => new Drive424KeyboardInventory.Row {
                    Action = row.Action, Fixed = row.Fixed, Available = false, Order = row.Order,
                    Keycaps = row.Keycaps.Skip(part * 4).Take(4).ToArray(),
                    Keys = string.Join(" ", row.Keycaps.Skip(part * 4).Take(4))
                })).ToArray();
            heading.text = inventory.Unavailable ? "Keyboard list unavailable" : "Keyboard list";
            heading.color = inventory.Unavailable ? new Color32(252, 165, 165, 255) : Color.white;
            revision = VehiclePhysics.UI.InputSetupDialog.ConfigurationRevision;
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject; child.SetActive(false);
                if (Application.isPlaying) Object.Destroy(child); else Object.DestroyImmediate(child);
            }
            rowGraphics.Clear(); rowRects.Clear();
            float y = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                var group = rows[i];
                var paired = rows[Mathf.Min(rows.Length - 1, i % 2 == 0 ? i + 1 : i - 1)];
                int caps = Mathf.Max(group.Available ? 0 : group.Keycaps.Length, paired.Available ? 0 : paired.Keycaps.Length);
                float rowHeight = Mathf.Max(80, Mathf.CeilToInt(caps / 2f) * 48 + 4);
                var row = DrivingMenuStyle.Rect(content, group.Keys + " · " + group.Action, i % 2 * 416, y, 392, rowHeight - 4);
                if (group.Available) style.Label(row, group.Keys, 0, 0, 96, rowHeight - 4, 20, DrivingMenuStyle.Muted);
                else for (int key = 0; key < group.Keycaps.Length; key++)
                    new DrivingKeycap(style, row, key % 2 * 48, key / 2 * 48, 44).SetLabel(group.Keycaps[key]);
                string action = group.Action.Replace("Steering / UI navigation", "Steering / menus")
                    .Replace("Throttle / UI navigation", "Throttle / menus").Replace("Brake / UI navigation", "Brake / menus")
                    .Replace("Shortcut modifier", "Modifier").Replace("UI confirm", "Confirm").Replace("UI cancel", "Back / cancel");
                var label = style.Label(row, action, 108, 0, 264, rowHeight - 4, 22, group.Available ? DrivingMenuStyle.Muted : Color.white);
                label.gameObject.name = "Action"; label.horizontalOverflow = HorizontalWrapMode.Wrap;
                if (group.Fixed)
                {
                    var icon = DrivingMenuStyle.Rect(row, "Cannot be reassigned", 382, (rowHeight - 14) / 2, 10, 14);
                    style.Fill(DrivingMenuStyle.Rect(icon, "Body", 0, 5, 10, 8), DrivingMenuStyle.Muted);
                    style.Fill(DrivingMenuStyle.Rect(icon, "Shackle", 2, 0, 6, 6), DrivingMenuStyle.Muted);
                }
                rowRects.Add(row); rowGraphics.Add(row.GetComponentsInChildren<Graphic>());
                if (i % 2 == 1 || i == rows.Length - 1) y += rowHeight;
            }
            content.sizeDelta = new Vector2(808, Mathf.Max(viewport.rect.height, y));
            content.anchoredPosition = Vector2.zero; scroll.velocity = Vector2.zero;
            clippedScroll = float.NaN; Clip();
        }
        public void Tick()
        {
            if (!Root.gameObject.activeInHierarchy) return;
            if (revision != VehiclePhysics.UI.InputSetupDialog.ConfigurationRevision) Refresh();
            Clip();
        }
        void Move(float amount)
        {
            scroll.velocity = Vector2.zero;
            float y = Mathf.Clamp(content.anchoredPosition.y + amount, 0, Mathf.Max(0, content.rect.height - viewport.rect.height));
            content.anchoredPosition = new Vector2(0, y); Clip();
        }
        void Clip()
        {
            if (!isVr || clippedScroll == content.anchoredPosition.y) return;
            clippedScroll = content.anchoredPosition.y;
            // The cockpit shader has no screen-space stencil. Clip whole rows
            // using local coordinates, without world-space precision loss.
            for (int i = 0; i < rowGraphics.Count; i++)
            {
                float top = -rowRects[i].anchoredPosition.y - clippedScroll;
                bool visible = top >= -1 && top + rowRects[i].rect.height <= viewport.rect.height + 1;
                foreach (var graphic in rowGraphics[i]) if (graphic) graphic.enabled = visible;
            }
        }
    }
}
