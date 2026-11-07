#if UNITY_2020_3_OR_NEWER
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace VehiclePhysics
{
    // Created only while recentering. World-space UI follows the stereo camera in both eyes.
    internal sealed class VRRecenterGuide : IDisposable
    {
        readonly GameObject root;
        readonly Text angle;
        readonly Text instruction;
        readonly Material material;

        public VRRecenterGuide(Camera camera, string key)
        {
            root = new GameObject("VR Recenter Guide", typeof(RectTransform), typeof(Canvas));
            root.SetActive(false);
            root.layer = 5; // UI, separate from the dashboard's render-texture layer.
            var rect = (RectTransform)root.transform;
            rect.SetParent(camera.transform, false);
            rect.localPosition = new Vector3(0, 0, Mathf.Max(1f, camera.nearClipPlane + .1f));
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one * .001f;
            rect.sizeDelta = new Vector2(560, 300);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera;
            canvas.sortingOrder = 32767;
            // Keep the guide readable even when looking toward the cockpit or bodywork.
            material = new Material(Resources.Load<Shader>("VRRecenterGuide"));
            var background = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            background.layer = root.layer;
            background.transform.SetParent(rect, false);
            var panel = (RectTransform)background.transform;
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.one;
            panel.sizeDelta = Vector2.zero;
            var image = background.GetComponent<Image>();
            image.color = new Color32(8, 11, 13, 240);
            image.material = material;
            image.raycastTarget = false;

#if UNITY_2022_2_OR_NEWER
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            var font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
            AddText("Label", "HEAD LEVEL", font, 32, 94, 48);
            angle = AddText("Angle", "--°", font, 76, 14, 100);
            instruction = AddText("Instruction", "Aim for 0°\nRelease " + key + " to recenter", font, 24, -94, 70);
        }

        public void SetReleaseControl(string control) => instruction.text = "Aim for 0°\nRelease " + control + " to recenter";

        public void Show(float degrees)
        {
            bool available = !float.IsNaN(degrees) && !float.IsInfinity(degrees);
            angle.text = available ? degrees.ToString("0", CultureInfo.InvariantCulture) + "°" : "--°";
            angle.color = !available ? (Color)new Color32(167, 176, 184, 255)
                : degrees <= 1f ? (Color)new Color32(105, 230, 161, 255) : new Color32(255, 194, 107, 255);
            root.SetActive(true);
        }

        public void Hide() => root.SetActive(false);

        Text AddText(string name, string value, Font font, int size, float y, float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.layer = root.layer;
            go.transform.SetParent(root.transform, false);
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(520, height);
            rect.anchoredPosition = new Vector2(0, y);
            var text = go.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.material = material;
            text.raycastTarget = false;
            text.supportRichText = false;
            text.text = value;
            return text;
        }

        public void Dispose()
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(root);
                UnityEngine.Object.Destroy(material);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }
    }
}
#endif
