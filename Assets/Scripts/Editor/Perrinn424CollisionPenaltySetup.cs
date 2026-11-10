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
                penalty.bodyCollider = car.transform.Find("Collider").GetComponent<BoxCollider>();
                if (penalty.bodyCollider == null) throw new InvalidOperationException("Approved body collider is missing.");
                penalty.limiter = .4f;
                penalty.durationSeconds = 5;
                PrefabUtility.SaveAsPrefabAsset(car, BasePath);
            }
            finally { PrefabUtility.UnloadPrefabContents(car); }

            var dash = PrefabUtility.LoadPrefabContents(DashPath);
            try
            {
                var display = dash.GetComponent<DashboardDisplay>();
                var normal = dash.transform.Find("Canvas/Display") as RectTransform;
                if (normal == null || display == null) throw new InvalidOperationException("Mini dash layout is missing.");
                var previous = normal.parent.Find("Collision penalty");
                if (previous != null) UnityEngine.Object.DestroyImmediate(previous.gameObject);
                var overlay = new GameObject("Collision penalty", typeof(RectTransform), typeof(Image));
                overlay.layer = normal.gameObject.layer;
                var rect = (RectTransform)overlay.transform;
                rect.SetParent(normal.parent, false);
                // The physical mini LCD samples UV y=0..0.44, not the full texture.
                // Fit the complete warning into that area, independently of canvas size.
                // The display root scales its UI, but camera projection ignores
                // transform scale. Convert texture coordinates into canvas anchors.
                rect.anchorMin = CameraAnchor(Vector2.zero, dash.transform.localScale);
                rect.anchorMax = CameraAnchor(new Vector2(1, .44f), dash.transform.localScale);
                rect.pivot = new Vector2(.5f, .5f);
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                var background = overlay.GetComponent<Image>();
                background.color = new Color32(24, 13, 3, 255);
                background.raycastTarget = false;
                var amber = new Color32(255, 190, 65, 255);
                AddText(rect, display.speedMps.font, "Collision", "COLLISION", .70f, .96f, 90, amber);
                AddText(rect, display.speedMps.font, "Restriction", "SPEED LIMITED", .44f, .68f, 72, amber);
                display.collisionCountdown = AddText(rect, display.speedMps.font, "Countdown", "5 s", .04f, .42f, 160, Color.white);
                display.normalDisplay = normal.gameObject;
                display.collisionDisplay = overlay;
                normal.gameObject.SetActive(true);
                overlay.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(dash, DashPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(dash); }
            Perrinn424CollisionBoundarySetup.Validate();
            Perrinn424CadProductionValidator.Run();
            Debug.Log("424_COLLISION_PENALTY_SETUP_PASS");
        }

        static Vector2 CameraAnchor(Vector2 viewport, Vector3 scale)
        {
            return new Vector2(.5f + (viewport.x - .5f) / scale.x, .5f + (viewport.y - .5f) / scale.y);
        }

        static Text AddText(RectTransform parent, Font font, string name, string value, float bottom, float top, int size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(.04f, bottom);
            rect.anchorMax = new Vector2(.96f, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var text = go.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 16;
            text.resizeTextMaxSize = size;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = color;
            text.text = value;
            text.raycastTarget = false;
            return text;
        }
    }
}
