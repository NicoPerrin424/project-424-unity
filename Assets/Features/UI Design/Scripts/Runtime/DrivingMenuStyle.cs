using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    internal sealed class DrivingMenuStyle
    {
        public static readonly Color Background = new Color32(14, 20, 25, 255);
        public static readonly Color ButtonColor = new Color32(39, 53, 62, 255);
        public static readonly Color Accent = new Color32(0, 235, 235, 255);
        public static readonly Color Highlight = new Color32(0, 105, 119, 255);
        public static readonly Color Muted = new Color32(176, 196, 205, 255);
        public static readonly Color Line = new Color32(49, 66, 75, 255);

        readonly Font font;
        readonly Material material;
        readonly float fontDensity;

        public DrivingMenuStyle(Material material = null, float fontDensity = 1)
        {
            this.material = material;
            this.fontDensity = fontDensity;
#if UNITY_2022_2_OR_NEWER
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
        }

        public static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
        {
            var root = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)root.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        public Image Fill(RectTransform rect, Color color, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.material = material;
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        public Text Label(Transform parent, string text, float x, float y, float width, float height, int size, Color color,
            FontStyle weight = FontStyle.Normal, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var rect = Rect(parent, text, x, y, width * fontDensity, height * fontDensity);
            rect.localScale = Vector3.one / fontDensity;
            var label = rect.gameObject.AddComponent<Text>();
            label.font = font;
            label.material = material;
            label.text = text;
            label.fontSize = Mathf.RoundToInt(size * fontDensity);
            label.fontStyle = weight;
            label.alignment = alignment;
            label.color = color;
            label.raycastTarget = false;
            return label;
        }

        public Button Button(Transform parent, string label, float x, float y, float width, float height, UnityAction action,
            bool primary = false, bool repeat = false)
        {
            var rect = Rect(parent, label, x, y, width, height);
            var normal = primary ? Highlight : ButtonColor;
            var graphic = Fill(rect, normal, material == null);
            Button button = repeat ? rect.gameObject.AddComponent<CarSetupStepButton>() : rect.gameObject.AddComponent<Button>();
            button.targetGraphic = graphic;
            if (material != null)
            {
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
            }
            var colors = button.colors;
            colors.normalColor = material == null ? Color.white : normal;
            colors.highlightedColor = colors.selectedColor = material == null
                ? new Color32(150, 255, 255, 255)
                : Highlight;
            colors.pressedColor = new Color32(145, 192, 204, 255);
            button.colors = colors;
            if (action != null) button.onClick.AddListener(action);
            Label(rect, label, 8, 0, width - 16, height, 23, Color.white, FontStyle.Bold, TextAnchor.MiddleCenter);
            return button;
        }
    }
}
