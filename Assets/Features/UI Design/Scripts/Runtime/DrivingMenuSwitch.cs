using UnityEngine;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    // Texture-free pill and thumb remain sharp in both headset eyes.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class DrivingMenuSwitch : MaskableGraphic
    {
        public bool On, Available = true;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var bounds = rectTransform.rect;
            Color track = On ? Perrinn.Drive424.SetupMenuDefinition.Shared.Accent : new Color32(84, 97, 112, 255);
            if (!Available) track = new Color32(57, 73, 88, 255);
            Pill(mesh, bounds, track);
            float diameter = bounds.height - 6;
            var thumb = new Rect(On ? bounds.xMax - diameter - 3 : bounds.xMin + 3, bounds.yMin + 3, diameter, diameter);
            Pill(mesh, thumb, On ? Perrinn.Drive424.SetupMenuDefinition.Shared.AccentInk : Color.white);
        }
        static void Pill(VertexHelper mesh, Rect bounds, Color tint)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(bounds.center, tint, Vector2.zero);
            float radius = bounds.height / 2;
            for (int i = 0; i <= 32; i++)
            {
                float angle = i * Mathf.PI * 2 / 32;
                float center = Mathf.Cos(angle) >= 0 ? bounds.xMax - radius : bounds.xMin + radius;
                mesh.AddVert(new Vector2(center + Mathf.Cos(angle) * radius, bounds.center.y + Mathf.Sin(angle) * radius), tint, Vector2.zero);
                if (i > 0) mesh.AddTriangle(start, start + i, start + i + 1);
            }
        }
    }
}
