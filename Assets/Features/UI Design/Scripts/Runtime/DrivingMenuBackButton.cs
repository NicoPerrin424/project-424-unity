using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VersionCompatibility;

namespace Perrinn424.UI
{
    // Identical navigation geometry and neutral styling on every menu page.
    [DisallowMultipleComponent]
    public sealed class DrivingMenuBackButton : MonoBehaviour
    {
        public const float Width = 188, Height = 52, Right = 32, Top = 24;
        float rightOffset, topOffset;
        Text label;
        RectTransform cap;
        public void Fit(float referenceScale, float width = Width)
        {
            var rect = (RectTransform)transform;
            float ratio = referenceScale / Mathf.Max(.000001f, transform.parent.lossyScale.x);
            var position = new Vector2(rightOffset - Right * ratio, topOffset - Top * ratio);
            if (Mathf.Approximately(rect.localScale.x, ratio) && rect.anchoredPosition == position && rect.sizeDelta.x == width) return;
            rect.localScale = Vector3.one * ratio;
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(width, Height);
            float density = 1 / label.rectTransform.localScale.x;
            label.rectTransform.sizeDelta = new Vector2((width - 74) * density, Height * density);
            if (cap) cap.anchoredPosition = new Vector2(width - cap.rect.width - 14, (Height - cap.rect.height) / -2);
        }
        internal static Button Create(DrivingMenuStyle style, Transform parent, UnityAction action,
            string identity = DrivingMenu.BackLabel, float right = Right, float top = Top)
        {
            var button = style.Button(parent, identity, 0, 0, Width, Height, action);
            Place(style, button, DrivingMenuShortcuts.BackKey, right, top);
            return button;
        }
        internal static DrivingKeycap Place(DrivingMenuStyle style, Button button, UnityKey key = DrivingMenuShortcuts.BackKey,
            float right = Right, float top = Top)
        {
            var marker = button.GetComponent<DrivingMenuBackButton>();
            if (!marker) marker = button.gameObject.AddComponent<DrivingMenuBackButton>();
            marker.rightOffset = Right - right; marker.topOffset = Top - top;
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
            rect.anchoredPosition = new Vector2(-right, -top);
            rect.sizeDelta = new Vector2(Width, Height);
            var text = button.GetComponentInChildren<Text>();
            float density = 1 / text.rectTransform.localScale.x;
            text.text = "Back"; text.fontStyle = FontStyle.Bold;
            text.fontSize = Mathf.RoundToInt(23 * density);
            text.rectTransform.sizeDelta = new Vector2((Width - 16) * density, Height * density);
            var colours = button.colors;
            bool vr = button.transition == Selectable.Transition.None;
            colours.normalColor = vr ? DrivingMenuStyle.ButtonColor : Color.white;
            colours.highlightedColor = colours.selectedColor = vr ? DrivingMenuStyle.Highlight : new Color32(150, 255, 255, 255);
            colours.pressedColor = new Color32(145, 192, 204, 255);
            button.colors = colours; button.targetGraphic.color = DrivingMenuStyle.ButtonColor;
            text.color = Color.white;
            marker.label = text;
            var keycap = DrivingKeycap.Beside(style, button); keycap.Set(key);
            marker.cap = (RectTransform)button.transform.GetChild(button.transform.childCount - 1);
            return keycap;
        }
    }
}
