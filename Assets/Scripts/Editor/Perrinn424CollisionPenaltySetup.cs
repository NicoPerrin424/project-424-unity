using System;
using Perrinn424;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Perrinn424.EditorTools
{
    public static class Perrinn424CollisionPenaltySetup
    {
        const string BasePath = "Assets/424 Setups/PERRINN 424 base.prefab";
        const string DashPath = "Assets/Features/Onboard Displays/Mini Dash Display.prefab";

        [MenuItem("PERRINN 424/Development/Car/Collisions/Configure penalty", priority = 184)]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before authoring the collision penalty.");
            var car = PrefabUtility.LoadPrefabContents(BasePath);
            try
            {
                var penalty = car.GetComponent<Perrinn424CollisionPenalty>();
                if (penalty == null) penalty = car.AddComponent<Perrinn424CollisionPenalty>();
                penalty.bodyCollider = car.transform.Find("Collider").GetComponent<Collider>();
                if (penalty.bodyCollider == null) throw new InvalidOperationException("Approved body collider is missing.");
                penalty.limiter = .4f;
                PrefabUtility.SaveAsPrefabAsset(car, BasePath);
            }
            finally { PrefabUtility.UnloadPrefabContents(car); }

            ConfigureMiniDash();
            Perrinn424CollisionBoundarySetup.Validate();
            Perrinn424CadProductionValidator.Run();
            Debug.Log("424_COLLISION_PENALTY_SETUP_PASS");
        }

        public static void ConfigureMiniDash()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before authoring the mini dash.");
            var dash = PrefabUtility.LoadPrefabContents(DashPath);
            try
            {
                var display = dash.GetComponent<DashboardDisplay>();
                var normal = dash.transform.Find("Canvas/Display") as RectTransform;
                if (normal == null || display == null) throw new InvalidOperationException("Mini dash layout is missing.");
                var delta = normal.Find("Lap delta") as RectTransform;
                if (delta == null)
                {
                    delta = CreateRect(normal, "Lap delta");
                    delta.anchorMin = Vector2.zero;
                    delta.anchorMax = Vector2.one;
                    delta.offsetMin = delta.offsetMax = Vector2.zero;
                    display.timeDifference.transform.SetParent(delta, false);
                    normal.Find("Delta caption").SetParent(delta, false);
                }

                // Share the central delta footprint on the physical LCD. Never
                // cover or deactivate the speed, gear or top DRS indicator.
                var warning = normal.Find("Collision penalty") as RectTransform
                    ?? normal.parent.Find("Collision penalty") as RectTransform;
                if (warning == null) warning = CreateRect(normal, "Collision penalty");
                warning.SetParent(normal, false);
                warning.anchorMin = warning.anchorMax = new Vector2(.5f, 1f);
                warning.pivot = new Vector2(.5f, 1f);
                warning.anchoredPosition = new Vector2(0, -26);
                warning.sizeDelta = new Vector2(610, 266);
                var background = warning.GetComponent<Image>();
                if (background != null) UnityEngine.Object.DestroyImmediate(background);
                var amber = new Color32(255, 190, 65, 255);
                foreach (string obsolete in new[] { "Countdown", "Underline" })
                {
                    var child = warning.Find(obsolete);
                    if (child != null) UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
                var track = warning.Find("Penalty bar") as RectTransform;
                if (track == null) track = CreateRect(warning, "Penalty bar");
                track.anchorMin = track.anchorMax = new Vector2(.5f, 1);
                track.pivot = new Vector2(.5f, .5f);
                track.anchoredPosition = new Vector2(0, -85);
                track.sizeDelta = new Vector2(590, 64);
                var trackImage = track.GetComponent<Image>() ?? track.gameObject.AddComponent<Image>();
                trackImage.color = new Color32(43, 43, 43, 255);
                trackImage.raycastTarget = false;
                var fill = track.Find("Remaining") as RectTransform;
                if (fill == null) fill = CreateRect(track, "Remaining");
                fill.anchorMin = Vector2.zero;
                fill.anchorMax = Vector2.one;
                fill.offsetMin = fill.offsetMax = Vector2.zero;
                display.collisionBar = fill.GetComponent<Image>() ?? fill.gameObject.AddComponent<Image>();
                display.collisionBar.color = amber;
                display.collisionBar.raycastTarget = false;
                AddText(warning, display.speedMps.font, "Collision", "TRACK LIMITS", -162, 100, 60, amber);
                display.normalDisplay = delta.gameObject;
                display.collisionDisplay = warning.gameObject;
                normal.gameObject.SetActive(true);
                delta.gameObject.SetActive(true);
                warning.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(dash, DashPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(dash); }
        }

        static RectTransform CreateRect(RectTransform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            return rect;
        }

        static Text AddText(RectTransform parent, Font font, string name, string value,
            float y, float height, int size, Color color)
        {
            var rect = parent.Find(name) as RectTransform;
            if (rect == null) rect = CreateRect(parent, name);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.pivot = new Vector2(.5f, 1);
            rect.anchoredPosition = new Vector2(0, y);
            rect.sizeDelta = new Vector2(610, height);
            var text = rect.GetComponent<Text>() ?? rect.gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 16;
            text.resizeTextMaxSize = size;
            text.fontStyle = FontStyle.Normal;
            text.alignment = TextAnchor.UpperCenter;
            text.color = color;
            text.text = value;
            text.raycastTarget = false;
            return text;
        }
    }
}
