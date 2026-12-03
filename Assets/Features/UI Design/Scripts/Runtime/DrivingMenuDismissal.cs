using UnityEngine;

namespace Perrinn424.UI
{
    // Deliberate outside press/release only, in the same page and pointer context.
    // Looking away, panel gaps, cancelled drags and opening presses do nothing.
    public sealed class DrivingMenuDismissal
    {
        Transform pressedPage;
        bool pressedOutside;
        public bool Step(Transform page, bool outside, bool down, bool up)
        {
            if (page != pressedPage && !down) Reset();
            if (down) { pressedPage = page; pressedOutside = page != null && outside; }
            if (!up) return false;
            bool dismiss = page != null && page == pressedPage && pressedOutside && outside;
            Reset(); return dismiss;
        }
        public void Reset() { pressedPage = null; pressedOutside = false; }
        public static bool Outside(Transform page, Ray ray)
        {
            var rect = page as RectTransform;
            if (!rect || !rect.gameObject.activeInHierarchy) return false;
            if (!new Plane(rect.forward, rect.position).Raycast(ray, out float distance)) return false;
            var local = rect.InverseTransformPoint(ray.GetPoint(distance));
            return !rect.rect.Contains(new Vector2(local.x, local.y));
        }
    }
}
