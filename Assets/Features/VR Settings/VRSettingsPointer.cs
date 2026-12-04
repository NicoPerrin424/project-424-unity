using UnityEngine;
using Perrinn424.UI;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    // Mouse and controller presses share the same explicit click targets.
    public sealed class VRSettingsPointer
    {
        const float MaxGuideDistance = 3f;
        public Button Hovered { get; private set; }
        Button pressed;CarSetupStepButton repeating;bool repeatClick;

        public bool Step(Button target, bool down, bool up)
        {
            if (target != null && (!target.IsActive() || !target.IsInteractable())) target = null;
            if (target != Hovered)
            {
                Highlight(Hovered, false);
                Hovered = target;
                Highlight(Hovered, true);
            }
            if (down)
            {
                repeating?.StopHold();pressed=target;repeating=target as CarSetupStepButton;
                repeatClick=repeating && repeating.BeginHold(Time.unscaledTime);
            }
            if(repeatClick && target!=pressed)repeating?.StopHold();
            bool clicked=down && repeatClick;
            if (up)
            {
                var click = pressed;
                pressed = null;
                repeating?.StopHold();repeating=null;
                if (click != null && click == target) { clicked = true;if(!repeatClick)click.onClick.Invoke(); }
                repeatClick=false;
            }
            return clicked;
        }

        public void Reset()
        {
            repeating?.StopHold();repeating=null;repeatClick=false;
            Highlight(Hovered, false);
            Hovered = null;
            pressed = null;
        }

        static void Highlight(Button button, bool hover)
        {
            if (button != null && button.targetGraphic != null)
                button.targetGraphic.color = hover ? new Color32(0, 105, 119, 255) : button.colors.normalColor;
        }

        // Test rects in world space, independent of the desktop mirror resolution
        // and Unity's screen-space mouse module. Call only for the frontmost page.
        public static Button Pick(Transform page, Button[] buttons, Ray ray, out Vector3 point, Button retained = null, float margin = 0)
        {
            point = ray.GetPoint(MaxGuideDistance);
            if (!TryPageDistance(page, ray, out float distance)) return null;
            Vector3 intersection = ray.GetPoint(distance);
            // Iterate back to front so overlapping buttons respect visual order.
            for (int i = buttons.Length - 1; i >= 0; --i)
            {
                var button = buttons[i];
                if (!button.IsActive() || !button.IsInteractable()) continue;
                var rect = (RectTransform)button.transform;
                var local = rect.InverseTransformPoint(intersection);
                if (!rect.rect.Contains(new Vector2(local.x, local.y))) continue;
                point = intersection;
                return button;
            }
            // Keep controller hover stable across a small edge movement. Exact
            // hits above still win; a changed page/modal cannot retain old controls.
            if (retained != null && margin > 0 && retained.IsActive() && retained.IsInteractable()
                && System.Array.IndexOf(buttons, retained) >= 0)
            {
                var rect = (RectTransform)retained.transform;
                var local = rect.InverseTransformPoint(intersection);
                var bounds = rect.rect;
                bounds.xMin -= margin; bounds.xMax += margin;
                bounds.yMin -= margin; bounds.yMax += margin;
                if (bounds.Contains(new Vector2(local.x, local.y))) { point = intersection; return retained; }
            }
            point = ray.GetPoint(Mathf.Min(distance, MaxGuideDistance));
            return null;
        }

        internal static Vector3 GuidePoint(Transform page, Ray ray)
        {
            return ray.GetPoint(TryPageDistance(page, ray, out float distance)
                ? Mathf.Min(distance, MaxGuideDistance) : MaxGuideDistance);
        }

        static bool TryPageDistance(Transform page, Ray ray, out float distance)
        {
            distance = 0;
            return page != null && page.gameObject.activeInHierarchy
                && new Plane(page.forward, page.position).Raycast(ray, out distance);
        }
    }

    // Geometry stays sharp in both eyes and needs no pointer textures or fonts.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class VRSettingsCursor : MaskableGraphic
    {
        public bool mouse;

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (mouse)
            {
                AddTriangle(mesh, Vector2.zero, new Vector2(0, -27), new Vector2(19, -19), Color.black);
                AddTriangle(mesh, new Vector2(2, -4), new Vector2(2, -23), new Vector2(15, -18), Color.white);
                return;
            }
            for (int i = 0; i < 48; ++i)
            {
                float a = i * Mathf.PI * 2 / 48;
                float b = (i + 1) * Mathf.PI * 2 / 48;
                Color c = new Color(1, 1, 1, .6f);
                Vector2 p = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                Vector2 q = new Vector2(Mathf.Sin(b), Mathf.Cos(b));
                AddTriangle(mesh, p * 10, q * 10, p * 7, c);
                AddTriangle(mesh, q * 10, q * 7, p * 7, c);
            }
            AddTriangle(mesh, new Vector2(-2, -2), new Vector2(0, 2), new Vector2(2, -2), Color.white);
        }

        static void AddTriangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            int index = mesh.currentVertCount;
            mesh.AddVert(a, color, Vector2.zero);
            mesh.AddVert(b, color, Vector2.zero);
            mesh.AddVert(c, color, Vector2.zero);
            mesh.AddTriangle(index, index + 1, index + 2);
        }
    }
}
