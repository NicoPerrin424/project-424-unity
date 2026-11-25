using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Perrinn.Drive424;
namespace Perrinn424.UI
{
    // Pointer inspection and zoom use only the loaded day's activity metadata.
    internal sealed class Drive424ReplayTimeline : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,IPointerMoveHandler,IScrollHandler
    {
        public const int MaximumBars=360;
        static readonly long[] Intervals={1000,2000,5000,10000,15000,30000,60000,120000,300000};
        Slider slider;
        RectTransform area,hoverLine,hoverLabel,hoverBand;
        Text hoverText;
        RectTransform[] bars;
        Text[] ticks;
        Image[] fills;
        long step=300000;int count,highlighted=-1;
        Drive424RecordingIndex index;
        long day,start,span=86400000,current;
        bool inspecting;
        long[] starts=Array.Empty<long>();
        readonly List<RectTransform> markers=new List<RectTransform>();
        public long Start=>start;
        public bool Redrawing {get;private set;}
        public void Configure(Slider slider,RectTransform[] bars,Text[] ticks,Transform root)
        {
            this.slider=slider;this.bars=bars;this.ticks=ticks;area=(RectTransform)transform;
            if(slider is Drive424ReplaySeekSlider input) {
                input.SnapValue=value=>(float)(SelectedTime(value)-start);
                input.ResetZoom=()=>{SetWindow(day,86400000);Highlight(-1);hoverLine.gameObject.SetActive(false);hoverLabel.gameObject.SetActive(false);hoverBand.gameObject.SetActive(false);};
            }
            fills=bars.Select(bar=>bar.GetComponent<Image>()).ToArray();
            var style=new DrivingMenuStyle();
            hoverBand=DrivingMenuStyle.Rect(area,"Inspected bar",0,0,0,60);
            style.Fill(hoverBand,new Color32(0,235,235,24));
            hoverLine=DrivingMenuStyle.Rect(area,"Inspected time",0,-46,1,90);
            style.Fill(hoverLine,new Color32(203,212,222,180));
            hoverLabel=DrivingMenuStyle.Rect(root,"Inspected time label",0,76,108,28);
            style.Fill(hoverLabel,DrivingMenuStyle.Background);
            hoverText=style.Label(hoverLabel,"",0,0,108,28,20,Color.white,alignment:TextAnchor.MiddleCenter);
            hoverLine.gameObject.SetActive(false);hoverLabel.gameObject.SetActive(false);hoverBand.gameObject.SetActive(false);
        }
        public void SetDay(long selected,Drive424RecordingIndex data)
        {
            day=start=selected;span=86400000;index=data;
            starts=(data?.parts??Array.Empty<Drive424RecordingPart>()).SelectMany(part=>(part.raceStarts??Array.Empty<long>()).Take(4))
                .Where(at=>at>=day && at<day+86400000).Distinct().OrderBy(at=>at).Take(288).ToArray();Redraw();
        }
        public void SetTime(long at)
        {
            current=at;
            if(slider is Drive424ReplaySeekSlider input && input.PointerHeld)return;
            slider.SetValueWithoutNotify(Mathf.Clamp(at-start,0,span-1));
            var marker=slider.handleRect.Find("Playhead");if(marker)marker.gameObject.SetActive(at>=start && at<start+span);
        }
        void Redraw()
        {
            Redrawing=true;slider.maxValue=span-1;
            step=Interval(span);count=(int)((span+step-1)/step);
            if(slider is Drive424ReplaySeekSlider input)input.StepMilliseconds=step;
            Highlight(-1);
            var values=new float[bars.Length];
            if(index?.parts!=null)foreach(var part in index.parts)foreach(var point in part.activity??Array.Empty<Drive424RecordingActivity>()) {
                long instant=part.startedAt+point.second*1000L;
                int bin=(int)Math.Floor((instant-start)/(double)step);
                if(bin>=0 && bin<count)values[bin]=Mathf.Max(values[bin],point.close);
            }
            for(int i=0;i<bars.Length;i++) {
                bars[i].gameObject.SetActive(i<count);
                if(i>=count)continue;
                float x=(float)(i*step*(double)area.rect.width/span);
                float width=(float)(Math.Min(step,span-i*step)*(double)area.rect.width/span);
                bars[i].anchoredPosition=new Vector2(x,-60);
                bars[i].sizeDelta=new Vector2(Mathf.Max(.5f,width-1.5f),Mathf.Clamp01(values[i]/10)*58);
            }
            for(int i=0;i<ticks.Length;i++) {
                long at=start+span*i/(ticks.Length-1);
                ticks[i].text=at==day+86400000?"24:00":DateTimeOffset.FromUnixTimeMilliseconds(at).ToString(span<3600000?"HH:mm:ss":"HH:mm");
            }
            int shown=0;var style=new DrivingMenuStyle();
            foreach(long at in starts) {
                if(at<start || at>=start+span)continue;
                if(shown==markers.Count) {
                    var marker=DrivingMenuStyle.Rect(area,"Race start",0,68,2,10);
                    style.Fill(marker,new Color32(170,183,197,170));markers.Add(marker);
                }
                markers[shown].gameObject.SetActive(true);
                markers[shown++].anchoredPosition=new Vector2((float)((at-start)*(double)area.rect.width/span),-68);
            }
            for(int i=shown;i<markers.Count;i++)markers[i].gameObject.SetActive(false);
            SetTime(current);Redrawing=false;
        }
        public long SelectedTime(float value)=>InspectTime(value,out _);
        static long Interval(long duration)=>Intervals.First(value=>value*MaximumBars>=duration);
        int Bin(float value)=>Mathf.Clamp((int)Math.Floor((value+8d)/step),0,Math.Max(0,count-1));
        long InspectTime(float value,out bool race)
        {
            long instant=start+Bin(value)*step;race=Array.BinarySearch(starts,instant)>=0;return instant;
        }
        void Highlight(int bin)
        {
            if(highlighted==bin)return;
            if(highlighted>=0)fills[highlighted].color=DrivingMenuStyle.Highlight;
            highlighted=bin;
            if(bin>=0)fills[bin].color=DrivingMenuStyle.Accent;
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
            long at=InspectTime(fraction*(span-1),out bool race);
            int bin=Bin(fraction*(span-1));Highlight(bin);
            float x=(float)((at-start)*(double)area.rect.width/span);
            float cellWidth=(float)(Math.Min(step,start+span-at)*(double)area.rect.width/span);
            hoverBand.anchoredPosition=new Vector2(x,0);hoverBand.sizeDelta=new Vector2(cellWidth,60);
            float width=race?250:240;hoverLabel.sizeDelta=new Vector2(width,28);hoverText.rectTransform.sizeDelta=new Vector2(width,28);
            hoverLine.anchoredPosition=new Vector2(x,0);
            var position=hoverLabel.anchoredPosition;position.x=Mathf.Clamp(x+20-width*.5f,20,area.rect.width+20-width);hoverLabel.anchoredPosition=position;
            hoverText.text=race?"Race start · "+DateTimeOffset.FromUnixTimeMilliseconds(at).ToString("HH:mm:ss")
                :DateTimeOffset.FromUnixTimeMilliseconds(at).ToString("HH:mm:ss")+"–"+DateTimeOffset.FromUnixTimeMilliseconds(Math.Min(at+step,start+span)).ToString("HH:mm:ss");
        }
        public void OnPointerEnter(PointerEventData pointer){inspecting=true;hoverLine.gameObject.SetActive(true);hoverLabel.gameObject.SetActive(true);hoverBand.gameObject.SetActive(true);Inspect(pointer);}
        public void OnPointerExit(PointerEventData pointer){inspecting=false;Highlight(-1);hoverLine.gameObject.SetActive(false);hoverLabel.gameObject.SetActive(false);hoverBand.gameObject.SetActive(false);}
        public void OnPointerMove(PointerEventData pointer){if(inspecting)Inspect(pointer);}
        public void OnScroll(PointerEventData pointer)
        {
            if(pointer.scrollDelta.y==0 || !Fraction(pointer,out float fraction))return;
            long anchor=start+(long)(fraction*span);
            long next=(long)Math.Max(300000,Math.Min(86400000,span*(pointer.scrollDelta.y>0?.25:4)));
            SetWindow(anchor-(long)(fraction*next),next);Inspect(pointer);
        }
        public void SetWindow(long first,long duration)
        {
            long next=Math.Max(300000,Math.Min(86400000,duration/1000*1000));
            long interval=Interval(next);
            long selected=Math.Max(day,Math.Min((day+86400000-next)/interval*interval,first/interval*interval));
            if(selected==start && next==span)return;
            start=selected;span=next;Redraw();
        }
    }
}
