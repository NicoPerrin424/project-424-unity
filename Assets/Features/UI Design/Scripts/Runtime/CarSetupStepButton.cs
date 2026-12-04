using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    // Pointer-only repetition: keyboard shortcuts and assignment clicks keep their existing semantics.
    public sealed class CarSetupStepButton : Button, ICancelHandler
    {
        public Func<bool> CanRepeat;
        const float Delay=.4f, Interval=.1f, MaxHold=60f;
        bool holding, consumedClick;float nextStep, expires;int pointerId, steps;
        bool Ready=>IsActive() && IsInteractable() && CanRepeat!=null && CanRepeat();
        public bool BeginHold(float now)
        {
            StopHold();
            if(!Ready)return false;
            holding=consumedClick=true;steps=1;nextStep=now+Delay;expires=now+MaxHold;
            onClick.Invoke();
            if(!Ready)StopHold();
            return true;
        }
        public void AdvanceHold(float now)
        {
            if(!holding)return;
            if(!Ready || now>=expires || steps>=600){StopHold();return;}
            if(now<nextStep)return;
            // At most one step per frame, with no catch-up after a stall.
            nextStep=now+Interval;steps++;onClick.Invoke();
            if(!Ready)StopHold();
        }
        public void StopHold(){holding=false;}
        void Update()
        {
            if(!Application.isFocused){StopHold();return;}
            AdvanceHold(Time.unscaledTime);
        }
        public override void OnPointerDown(PointerEventData data)
        {
            base.OnPointerDown(data);
            if(data.button!=PointerEventData.InputButton.Left || holding)return;
            consumedClick=false;pointerId=data.pointerId;BeginHold(Time.unscaledTime);
        }
        public override void OnPointerUp(PointerEventData data)
        {
            base.OnPointerUp(data);
            if(data.button==PointerEventData.InputButton.Left && data.pointerId==pointerId)StopHold();
        }
        public override void OnPointerClick(PointerEventData data)
        {
            if(data.button!=PointerEventData.InputButton.Left || data.pointerId!=pointerId)return;
            if(consumedClick){consumedClick=false;return;}
            base.OnPointerClick(data);
        }
        public override void OnPointerExit(PointerEventData data){base.OnPointerExit(data);StopHold();}
        public void OnCancel(BaseEventData data){StopHold();}
        protected override void OnDisable(){StopHold();base.OnDisable();}
        void OnApplicationFocus(bool focused){if(!focused)StopHold();}
    }
}
