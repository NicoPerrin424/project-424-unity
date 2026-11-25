using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
namespace Perrinn424.UI
{
    internal sealed class Drive424ReplaySeekSlider : Slider,IEndDragHandler,IPointerClickHandler
    {
        public bool PointerHeld {get;private set;}
        public Action<PointerEventData> ResetZoom {get;set;}
        public Action<float,float,bool> ZoomRange {get;set;}
        public long StepMilliseconds {get;set;}=1000;
        int pointerId;
        float first;
        bool dragged;
        public override void OnPointerDown(PointerEventData pointer)
        {
            if(pointer.button!=PointerEventData.InputButton.Left || !IsActive() || !IsInteractable())return;
            PointerHeld=true;pointerId=pointer.pointerId;first=Position(pointer);dragged=false;
            if(EventSystem.current)EventSystem.current.SetSelectedGameObject(gameObject,pointer);
        }
        public override void OnInitializePotentialDrag(PointerEventData pointer){pointer.useDragThreshold=true;}
        public override void OnDrag(PointerEventData pointer)
        {
            if(!PointerHeld || pointer.pointerId!=pointerId)return;
            dragged=true;ZoomRange?.Invoke(first,Position(pointer),false);
        }
        public override void OnPointerUp(PointerEventData pointer)
        {
            if(PointerHeld && pointer.pointerId==pointerId) {
                PointerHeld=false;
                if(dragged)ZoomRange?.Invoke(first,Position(pointer),true);
            }
            base.OnPointerUp(pointer);
        }
        public void OnPointerClick(PointerEventData pointer)
        {
            if(pointer.button!=PointerEventData.InputButton.Left || !IsActive() || !IsInteractable() || dragged)return;
            // StandaloneInputModule sets clickCount AFTER pointerDown, before pointerClick.
            if(pointer.clickCount>=2){ResetZoom?.Invoke(pointer);return;}
            float next=Position(pointer);
            if(value==next)onValueChanged.Invoke(next);else value=next;
        }
        public void OnEndDrag(PointerEventData pointer){if(pointer.pointerId==pointerId)PointerHeld=false;}
        public override void OnMove(AxisEventData data)
        {
            if(IsActive() && IsInteractable() && (data.moveDir==MoveDirection.Left || data.moveDir==MoveDirection.Right)) {
                value+=(data.moveDir==MoveDirection.Left?-1:1)*StepMilliseconds;data.Use();return;
            }
            base.OnMove(data);
        }
        float Position(PointerEventData pointer)
        {
            var rect=(RectTransform)transform;
            if(RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,pointer.position,pointer.pressEventCamera,out var local))
                return Mathf.Lerp(minValue,maxValue,Mathf.Clamp01((local.x-rect.rect.xMin)/rect.rect.width));
            return value;
        }
        void Cancel(){PointerHeld=false;ZoomRange?.Invoke(0,0,false);}
        void OnApplicationFocus(bool focused){if(!focused)Cancel();}
        void OnApplicationPause(bool paused){if(paused)Cancel();}
        protected override void OnDisable(){Cancel();base.OnDisable();}
    }
}
