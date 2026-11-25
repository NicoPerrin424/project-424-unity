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
        int pointerId;
        public override void OnPointerDown(PointerEventData pointer)
        {
            if(pointer.button!=PointerEventData.InputButton.Left || !IsActive() || !IsInteractable())return;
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
        void Pick(PointerEventData pointer)
        {
            var rect=(RectTransform)transform;
            if(RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,pointer.position,pointer.pressEventCamera,out var local))
                normalizedValue=Mathf.Clamp01((local.x-rect.rect.xMin)/rect.rect.width);
        }
        void OnApplicationFocus(bool focused){if(!focused)PointerHeld=false;}
        void OnApplicationPause(bool paused){if(paused)PointerHeld=false;}
        protected override void OnDisable(){PointerHeld=false;base.OnDisable();}
    }
}
