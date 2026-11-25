using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
namespace Perrinn424.UI
{
    // Pointer position always selects the inspected instant, including on the
    // existing playhead. The normal Slider retains keyboard navigation and visuals.
    internal sealed class Drive424ReplaySeekSlider : Slider,IEndDragHandler
    {
        public bool PointerHeld {get;private set;}
        public Action<PointerEventData> ResetZoom {get;set;}
        public Func<float,float> SnapValue {get;set;}
        public long StepMilliseconds {get;set;}=1000;
        int pointerId;
        public override void OnPointerDown(PointerEventData pointer)
        {
            if(pointer.button!=PointerEventData.InputButton.Left || !IsActive() || !IsInteractable())return;
            if(pointer.clickCount>=2){PointerHeld=false;ResetZoom?.Invoke(pointer);return;}
            PointerHeld=true;pointerId=pointer.pointerId;
            if(EventSystem.current)EventSystem.current.SetSelectedGameObject(gameObject,pointer);
            Pick(pointer);
        }
        public override void OnDrag(PointerEventData pointer)
        {
            if(PointerHeld && pointer.pointerId==pointerId)Pick(pointer);
        }
        public override void OnPointerUp(PointerEventData pointer)
        {
            if(PointerHeld && pointer.pointerId==pointerId){Pick(pointer);PointerHeld=false;}
            base.OnPointerUp(pointer);
        }
        public void OnEndDrag(PointerEventData pointer){if(pointer.pointerId==pointerId)PointerHeld=false;}
        public override void OnMove(AxisEventData data)
        {
            if(IsActive() && IsInteractable() && (data.moveDir==MoveDirection.Left || data.moveDir==MoveDirection.Right)) {
                float next=value+(data.moveDir==MoveDirection.Left?-1:1)*StepMilliseconds;
                value=SnapValue?.Invoke(next)??next;data.Use();return;
            }
            base.OnMove(data);
        }
        void Pick(PointerEventData pointer)
        {
            var rect=(RectTransform)transform;
            if(RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,pointer.position,pointer.pressEventCamera,out var local))
            {
                float next=Mathf.Lerp(minValue,maxValue,Mathf.Clamp01((local.x-rect.rect.xMin)/rect.rect.width));
                value=SnapValue?.Invoke(next)??next;
            }
        }
        void OnApplicationFocus(bool focused){if(!focused)PointerHeld=false;}
        void OnApplicationPause(bool paused){if(paused)PointerHeld=false;}
        protected override void OnDisable(){PointerHeld=false;base.OnDisable();}
    }
}
