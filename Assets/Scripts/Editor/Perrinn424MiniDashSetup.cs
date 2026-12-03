using System;
using Perrinn424;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Perrinn424.EditorTools
{
    // All coordinates use the physical LCD's 1256 x 554 design space.
    public static class Perrinn424MiniDashSetup
    {
        const string DashPath = "Assets/Features/Onboard Displays/Mini Dash Display.prefab";
        const string Fonts = "Assets/Vehicle Physics Pro/Sample Assets/Art/Fonts/";
        public const float LcdUvHeight = .44000003f;
        static readonly Color White = new Color32(244, 246, 248, 255);
        static readonly Color Muted = new Color32(170, 183, 197, 255);
        static readonly Color Track = new Color32(57, 77, 97, 255);
        static readonly Color Amber = new Color32(255, 190, 65, 255);

        [MenuItem("PERRINN 424/Development/HUD/Configure mini dash", priority = 202)]
        public static void ConfigureMiniDash()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before authoring the mini dash.");
            var root = PrefabUtility.LoadPrefabContents(DashPath);
            try
            {
                // This object contains only the offscreen camera/canvas. Its old
                // non-uniform scale also distorted the screen-space canvas.
                root.transform.localScale = Vector3.one;
                var dash = root.GetComponent<DashboardDisplay>();
                var panel = root.transform.Find("Canvas/Display") as RectTransform;
                if (panel == null || dash == null) throw new InvalidOperationException("Mini dash layout is missing.");
                var previousIndicators = panel.Find("Driving indicators");
                if (previousIndicators)
                    for (int i = previousIndicators.childCount - 1; i >= 0; i--)
                        previousIndicators.GetChild(i).SetParent(panel, false);
                // The FBX LCD uses UV y=0..0.44. Cancel that mapping's vertical
                // enlargement without changing the mesh, camera or shared texture.
                panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(.5f, 0);
                panel.anchoredPosition = Vector2.zero;
                panel.sizeDelta = new Vector2(1256, 554);
                panel.localScale = new Vector3(1, LcdUvHeight, 1);
                var camera = root.GetComponentInChildren<Camera>();
                camera.backgroundColor = new Color32(8, 24, 40, 255);
                var numbers = AssetDatabase.LoadAssetAtPath<Font>(Fonts + "Play-Bold.ttf");
                var labels = AssetDatabase.LoadAssetAtPath<Font>(Fonts + "Play-Bold.ttf");
                if (numbers == null || labels == null) throw new InvalidOperationException("Dash fonts are missing.");

                Style(dash.speedMps, numbers, "61", 42, 120, 265, 210, 200, White, FontStyle.Italic);
                Style(dash.gear, numbers, "D", 1040, 120, 170, 210, 200, White, FontStyle.Italic);
                var speedCaption = panel.Find("Speed caption").GetComponent<Text>();
                Style(speedCaption, labels, "m/s", 42, 333, 265, 56, 40, White);
                Image(panel, "Left divider", 355, 140, 2, 270, Muted);
                Image(panel, "Right divider", 1005, 140, 2, 270, Muted);

                // Labels live outside the flashing indicators, so F/R remain
                // identifiable when no intervention is active.
                Image(panel, "Front slip track", 24, 16, 326, 46, Track).transform.SetAsFirstSibling();
                Image(panel, "Rear slip track", 1007, 16, 225, 46, Track).transform.SetAsFirstSibling();
                Place(dash.frontPowerCutImage.rectTransform, 24, 16, 326, 46);
                Place(dash.rearPowerCutImage.rectTransform, 1007, 16, 225, 46);
                Image(panel, "DRS track", 365, 16, 620, 46, Track).transform.SetAsFirstSibling();
                Place(dash.drsImage.rectTransform, 365, 16, 620, 46);
                Label(panel, labels, "Front slip label", "F", 24, 16, 326, 46, 40, White).transform.SetAsLastSibling();
                Label(panel, labels, "Rear slip label", "R", 1007, 16, 225, 46, 40, White).transform.SetAsLastSibling();
                dash.drsLabel = Label(panel, labels, "DRS label", "DRS", 365, 16, 620, 46, 40, Muted);
                dash.drsLabel.transform.SetAsLastSibling();

                var indicators = Rect(panel, "Driving indicators");
                Stretch(indicators);
                foreach (var indicator in new[] { panel.Find("Front slip track"), panel.Find("Rear slip track"),
                    panel.Find("DRS track"), dash.frontPowerCutImage.transform, dash.rearPowerCutImage.transform,
                    dash.drsImage.transform, panel.Find("Front slip label"), panel.Find("Rear slip label"), dash.drsLabel.transform })
                    indicator.SetParent(indicators, false);
                dash.drivingIndicators = indicators.gameObject;

                // Start lights replace the top strip without moving the driving
                // readouts or the independent false-start penalty presentation.
                var circle = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
                if (!circle) throw new InvalidOperationException("Start light sprite is missing.");
                dash.raceLights = new Image[5];
                for (int i = 0; i < dash.raceLights.Length; i++)
                {
                    var light = Image(panel, "Race start light " + (i + 1), 680 + i * 116, 20, 88, 88, Track);
                    light.sprite = circle;
                    light.preserveAspect = true;
                    dash.raceLights[i] = light;
                }
                dash.raceMessage = Label(panel, labels, "Race message", "", 24, 16, 620, 96, 56, White);
                dash.raceMessage.alignment = TextAnchor.MiddleLeft;
                dash.raceMessage.verticalOverflow = VerticalWrapMode.Truncate;
                dash.ShowRaceLights(0, false);

                var normal = (RectTransform)dash.normalDisplay.transform;
                Stretch(normal);
                Style(dash.timeDifference, numbers, "--.--", 385, 127, 590, 200, 160, White, FontStyle.Italic);
                var deltaCaption = normal.Find("Delta caption").GetComponent<Text>();
                Style(deltaCaption, labels, "DELTA", 385, 425, 590, 52, 34, White);
                var deltaTrack = Image(normal, "Delta bar", 400, 370, 560, 46, Track);
                dash.deltaBar = Fill(deltaTrack.rectTransform, "Difference", new Color32(16, 220, 80, 255));
                dash.deltaZeroMarker = Image(normal, "Delta zero", 679, 362, 2, 62, White);
                dash.deltaBar.enabled = false;
                dash.deltaZeroMarker.enabled = false;
                dash.deltaBarRangeSeconds = 1f;

                var penalty = (RectTransform)dash.collisionDisplay.transform;
                Place(penalty, 385, 113, 590, 370);
                foreach (string obsolete in new[] { "Underline" })
                {
                    var old = penalty.Find(obsolete);
                    if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
                }
                var background = penalty.GetComponent<Image>();
                if (background != null) UnityEngine.Object.DestroyImmediate(background);
                dash.collisionCountdown = Label(penalty, numbers, "Countdown", "4.8", 25, 14, 470, 200, 160, Amber, FontStyle.Italic);
                Label(penalty, labels, "Seconds", "s", 410, 96, 88, 112, 76, Amber);
                var penaltyTrack = Image(penalty, "Penalty bar", 15, 257, 560, 46, Track);
                dash.collisionBar = Fill(penaltyTrack.rectTransform, "Remaining", Amber);
                var caption = penalty.Find("Collision").GetComponent<Text>();
                Style(caption, labels, "TRACK LIMITS", 0, 312, 590, 52, 34, White);
                dash.normalDisplay.SetActive(true);
                dash.collisionDisplay.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, DashPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            Debug.Log("424_MINI_DASH_DESIGN_CONFIGURED");
        }

        static void Stretch(RectTransform rect)
        {
            rect.localScale = Vector3.one;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.localScale = Vector3.one;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        static RectTransform Rect(Transform parent, string name)
        {
            var rect = parent.Find(name) as RectTransform;
            if (rect == null)
            {
                rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
                rect.SetParent(parent, false);
            }
            rect.gameObject.layer = parent.gameObject.layer;
            return rect;
        }

        static Image Image(Transform parent, string name, float x, float y, float width, float height, Color colour)
        {
            var rect = Rect(parent, name);
            Place(rect, x, y, width, height);
            var image = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
            image.color = colour;
            image.raycastTarget = false;
            return image;
        }

        static Image Fill(RectTransform parent, string name, Color colour)
        {
            var image = Image(parent, name, 0, 0, parent.rect.width, parent.rect.height, colour);
            Stretch(image.rectTransform);
            return image;
        }

        static Text Label(Transform parent, Font font, string name, string value,
            float x, float y, float width, float height, int size, Color colour, FontStyle style = FontStyle.Normal)
        {
            var rect = Rect(parent, name);
            var label = rect.GetComponent<Text>() ?? rect.gameObject.AddComponent<Text>();
            Style(label, font, value, x, y, width, height, size, colour, style);
            return label;
        }

        static void Style(Text label, Font font, string value, float x, float y, float width, float height,
            int size, Color colour, FontStyle style = FontStyle.Normal)
        {
            Place(label.rectTransform, x, y, width, height);
            label.font = font;
            label.fontSize = size;
            label.fontStyle = style;
            label.resizeTextForBestFit = style == FontStyle.Italic;
            label.resizeTextMinSize = Mathf.Min(90, size);
            label.resizeTextMaxSize = size;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = colour;
            label.supportRichText = false;
            label.raycastTarget = false;
            label.text = value;
        }
    }
}
