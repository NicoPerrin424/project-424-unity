using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.UI;
using VersionCompatibility;

namespace Perrinn424.UI
{
    // The keyboard guide and action buttons share the same cap shape and naming.
    internal sealed class DrivingKeycap
    {
        readonly RectTransform root;
        readonly Text label;
        UnityKey key = (UnityKey)(-1);
        public DrivingKeycap(DrivingMenuStyle style, Transform parent, float x, float y, float size)
        {
            root = DrivingMenuStyle.Rect(parent, "Keycap", x, y, size, size);
            style.Fill(root, DrivingMenuStyle.ButtonColor);
            var shadow = root.gameObject.AddComponent<Shadow>();
            shadow.effectColor = DrivingMenuStyle.Line; shadow.effectDistance = new Vector2(0, -2);
            label = style.Label(root, "", 0, 0, size, size, size >= 44 ? 22 : 15,
                DrivingMenuStyle.Accent, alignment: TextAnchor.MiddleCenter);
        }
        public void Set(UnityKey value)
        {
            if (key == value) return;
            key = value;
            root.gameObject.SetActive(value != UnityKey.None && value < UnityKey.Mouse0);
            SetLabel(Drive424KeyboardInventory.KeyName(value));
        }
        public void SetLabel(string name)
        {
            root.name = "Keycap · " + name;
            label.text = name == "Backspace" ? "Bksp" : name == "Num Enter" ? "Num\nEnt" : name;
        }
        public static DrivingKeycap Beside(DrivingMenuStyle style, Button button, float clearance = 14)
        {
            var rect = (RectTransform)button.transform;
            float size = Mathf.Min(36, rect.rect.height - 12);
            var text = button.GetComponentInChildren<Text>();
            // Use the existing transform scale rather than assuming a font density.
            float density = 1 / text.rectTransform.localScale.x;
            var width = text.rectTransform.sizeDelta;
            width.x = (rect.rect.width - size - clearance - 24) * density;
            text.rectTransform.sizeDelta = width;
            text.alignment = TextAnchor.MiddleLeft;
            text.rectTransform.anchoredPosition = new Vector2(14, 0);
            return new DrivingKeycap(style, button.transform, rect.rect.width - size - clearance, (rect.rect.height - size) / 2, size);
        }
    }
}
