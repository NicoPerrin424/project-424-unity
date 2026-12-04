using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Perrinn424.UI
{
    // Raycast-only background consumes the closing gesture before it can reach
    // the cockpit/launcher. It is not a new visible or keyboard-focusable control.
    public sealed class DrivingMenuBackdrop : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IBeginDragHandler, IDragHandler
    {
        public Func<Transform> Context;
        public Func<RectTransform> Bounds;
        public Action Close;
        readonly DrivingMenuDismissal dismissal = new DrivingMenuDismissal();
        public void OnPointerDown(PointerEventData data) => Step(data, true, false);
        public void OnPointerUp(PointerEventData data) => Step(data, false, true);
        public void OnBeginDrag(PointerEventData data) => Step(data, false, false);
        public void OnDrag(PointerEventData data) => Step(data, false, false);
        void Step(PointerEventData data, bool down, bool up)
        {
            if (data.button != PointerEventData.InputButton.Left) return;
            var bounds = Bounds?.Invoke();
            bool outside = bounds && !RectTransformUtility.RectangleContainsScreenPoint(bounds, data.position, data.pressEventCamera);
            if (dismissal.Step(Context?.Invoke(), outside, down, up, data.position, EventSystem.current ? EventSystem.current.pixelDragThreshold : 5)) Close?.Invoke();
            data.Use();
        }
        void OnDisable() => dismissal.Reset();
        void OnApplicationFocus(bool focused) { if (!focused) dismissal.Reset(); }
    }
}
