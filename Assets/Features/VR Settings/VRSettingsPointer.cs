using UnityEngine;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    // Mouse press/release and gaze share the same targets. Dwell must leave the
    // controls after firing, so a newly opened modal cannot accept itself.
    public sealed class VRSettingsPointer
    {
        public const float DwellSeconds = 1.25f;
        public Button Hovered { get; private set; }
        public float Progress { get; private set; }
        Button pressed;
        float elapsed;
        bool latched;

        public void Step(Button target, bool down, bool up, bool gaze, float seconds)
        {
            if (target != null && (!target.IsActive() || !target.IsInteractable())) target = null;
            if (target != Hovered)
            {
                Highlight(Hovered, false);
                Hovered = target;
                Highlight(Hovered, true);
                elapsed = 0;
            }
            if (target == null) latched = false;
            if (down) { pressed = target; elapsed = 0; }
            if (up)
            {
                var click = pressed;
                pressed = null;
                if (click != null && click == target) Activate(click);
            }

            Progress = 0;
            if (!gaze || target == null || latched || down || up || pressed != null)
            {
                elapsed = 0;
                return;
            }
            elapsed += Mathf.Max(0, seconds);
            Progress = Mathf.Clamp01(elapsed / DwellSeconds);
            if (elapsed >= DwellSeconds) Activate(target);
        }

        void Activate(Button button)
        {
            latched = true;
            elapsed = 0;
            Progress = 0;
            button.onClick.Invoke();
        }

        public void Reset()
        {
            Highlight(Hovered, false);
            Hovered = null;
            pressed = null;
            elapsed = Progress = 0;
            latched = false;
        }

        static void Highlight(Button button, bool hover)
        {
            if (button != null && button.targetGraphic != null)
                button.targetGraphic.color = hover ? new Color32(0, 105, 119, 255) : button.colors.normalColor;
        }

        // Test rects in world space, independent of the desktop mirror resolution
        // and Unity's screen-space mouse module. Call only for the frontmost page.
        public static Button Pick(Transform page, Button[] buttons, Ray ray, out Vector3 point)
        {
            point = ray.GetPoint(1.35f);
            if (page == null || !page.gameObject.activeInHierarchy) return null;
            var plane = new Plane(page.forward, page.position);
            if (!plane.Raycast(ray, out float distance)) return null;
            point = ray.GetPoint(distance);
            // Iterate back to front so overlapping buttons respect visual order.
            for (int i = buttons.Length - 1; i >= 0; --i)
            {
                var button = buttons[i];
                if (!button.IsActive() || !button.IsInteractable()) continue;
                var rect = (RectTransform)button.transform;
                var local = rect.InverseTransformPoint(point);
                if (rect.rect.Contains(new Vector2(local.x, local.y))) return button;
            }
            return null;
        }
    }

    // Geometry stays sharp in both eyes and needs no pointer textures or fonts.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class VRSettingsCursor : MaskableGraphic
    {
        public bool mouse;
        public float progress;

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
                Color c = i / 48f < progress ? (Color)new Color32(0, 235, 235, 255) : new Color(1, 1, 1, .6f);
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
