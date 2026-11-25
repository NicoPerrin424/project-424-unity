using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Perrinn.Drive424;
namespace Perrinn424.UI
{
    // Pointer inspection and zoom use only the loaded day's activity metadata.
    internal sealed class Drive424ReplayTimeline : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,IPointerMoveHandler,IScrollHandler
    {
        Slider slider;
        RectTransform area,hoverLine,hoverLabel;
        Text hoverText;
        RectTransform[] bars;
        Text[] ticks;
        Drive424RecordingIndex index;
        long day,start,span=86400000,current;
        bool inspecting;
        public long Start=>start;
        public bool Redrawing {get;private set;}
        public void Configure(Slider slider,RectTransform[] bars,Text[] ticks,Transform root)
        {
            this.slider=slider;this.bars=bars;this.ticks=ticks;area=(RectTransform)transform;
            var style=new DrivingMenuStyle();
            hoverLine=DrivingMenuStyle.Rect(area,"Inspected time",0,-46,1,90);
            style.Fill(hoverLine,new Color32(203,212,222,180));
            hoverLabel=DrivingMenuStyle.Rect(root,"Inspected time label",0,76,108,28);
            style.Fill(hoverLabel,DrivingMenuStyle.Background);
            hoverText=style.Label(hoverLabel,"",0,0,108,28,20,Color.white,alignment:TextAnchor.MiddleCenter);
            hoverLine.gameObject.SetActive(false);hoverLabel.gameObject.SetActive(false);
        }
        public void SetDay(long selected,Drive424RecordingIndex data)
        {
            day=start=selected;span=86400000;index=data;Redraw();
        }
        public void SetTime(long at)
        {
            current=at;slider.SetValueWithoutNotify(Mathf.Clamp(at-start,0,span-1));
            var marker=slider.handleRect.Find("Playhead");if(marker)marker.gameObject.SetActive(at>=start && at<start+span);
        }
        void Redraw()
        {
            Redrawing=true;slider.maxValue=span-1;
            var values=new float[bars.Length];
            if(index?.parts!=null)foreach(var part in index.parts)foreach(var point in part.activity??Array.Empty<Drive424RecordingActivity>()) {
                long instant=part.startedAt+point.second*1000L;
                int bin=(int)Math.Floor((instant-start)*(double)bars.Length/span);
                if(bin>=0 && bin<values.Length)values[bin]=Mathf.Max(values[bin],point.close);
            }
            for(int i=0;i<bars.Length;i++)bars[i].sizeDelta=new Vector2(bars[i].sizeDelta.x,Mathf.Clamp01(values[i]/10)*58);
            for(int i=0;i<ticks.Length;i++) {
                long at=start+span*i/(ticks.Length-1);
                ticks[i].text=at==day+86400000?"24:00":DateTimeOffset.FromUnixTimeMilliseconds(at).ToString(span<3600000?"HH:mm:ss":"HH:mm");
            }
            SetTime(current);Redrawing=false;
        }
        bool Fraction(PointerEventData pointer,out float fraction)
        {
            fraction=0;
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(area,pointer.position,pointer.pressEventCamera,out var local))return false;
            fraction=Mathf.Clamp01((local.x-area.rect.xMin)/area.rect.width);return true;
        }
        void Inspect(PointerEventData pointer)
        {
            if(!Fraction(pointer,out float fraction))return;
            float x=fraction*area.rect.width;
            hoverLine.anchoredPosition=new Vector2(x,0);
            var position=hoverLabel.anchoredPosition;position.x=Mathf.Clamp(x+20-54,20,area.rect.width+20-108);hoverLabel.anchoredPosition=position;
            hoverText.text=DateTimeOffset.FromUnixTimeMilliseconds(start+(long)(fraction*(span-1))).ToString("HH:mm:ss");
        }
        public void OnPointerEnter(PointerEventData pointer){inspecting=true;hoverLine.gameObject.SetActive(true);hoverLabel.gameObject.SetActive(true);Inspect(pointer);}
        public void OnPointerExit(PointerEventData pointer){inspecting=false;hoverLine.gameObject.SetActive(false);hoverLabel.gameObject.SetActive(false);}
        public void OnPointerMove(PointerEventData pointer){if(inspecting)Inspect(pointer);}
        public void OnScroll(PointerEventData pointer)
        {
            if(pointer.scrollDelta.y==0 || !Fraction(pointer,out float fraction))return;
            long anchor=start+(long)(fraction*span);
            long next=(long)Math.Max(300000,Math.Min(86400000,span*(pointer.scrollDelta.y>0?.25:4)));
            start=Math.Max(day,Math.Min(day+86400000-next,anchor-(long)(fraction*next)));span=next;
            Redraw();Inspect(pointer);
        }
    }
}
