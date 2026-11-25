using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Perrinn.Drive424;
namespace Perrinn424.UI
{
    internal sealed class Drive424ReplayTimeline : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,IPointerMoveHandler,IScrollHandler
    {
        const int Samples=360;
        static readonly long[] Intervals={1000,2000,5000,10000,15000,30000,60000,120000,300000};
        Slider slider;
        RectTransform area,hoverLabel,selection,progress;
        Text hoverText;
        Text[] ticks;
        Drive424ReplayActivityCurve curve;
        Drive424RecordingIndex index;
        long day,start,span=86400000,current;
        bool inspecting;
        long[] starts=Array.Empty<long>();
        readonly List<RectTransform> markers=new List<RectTransform>();
        public long Start=>start;
        public bool Redrawing {get;private set;}
        public void Configure(Slider slider,Text[] ticks,Transform root)
        {
            this.slider=slider;this.ticks=ticks;area=(RectTransform)transform;
            var style=new DrivingMenuStyle();
            var graph=DrivingMenuStyle.Rect(area,"Recorded activity",0,-60,area.rect.width,60);
            curve=graph.gameObject.AddComponent<Drive424ReplayActivityCurve>();curve.raycastTarget=false;
            graph.SetAsFirstSibling();
            progress=(RectTransform)area.Find("Progress");
            selection=DrivingMenuStyle.Rect(area,"Zoom range",0,-60,0,60);style.Fill(selection,new Color32(203,212,222,35));
            hoverLabel=DrivingMenuStyle.Rect(root,"Inspected time label",0,76,108,28);
            style.Fill(hoverLabel,DrivingMenuStyle.Background);
            hoverText=style.Label(hoverLabel,"",0,0,108,28,20,Color.white,alignment:TextAnchor.MiddleCenter);
            hoverLabel.gameObject.SetActive(false);selection.gameObject.SetActive(false);
            if(slider is Drive424ReplaySeekSlider input) {
                input.ResetZoom=pointer=>{SetWindow(day,86400000);OnPointerEnter(pointer);};
                input.ZoomRange=Range;
            }
        }
        public void SetDay(long selected,Drive424RecordingIndex data)
        {
            day=start=selected;span=86400000;UpdateIndex(data);
        }
        public void UpdateIndex(Drive424RecordingIndex data)
        {
            index=data;
            starts=(data?.parts??Array.Empty<Drive424RecordingPart>()).SelectMany(part=>(part.raceStarts??Array.Empty<long>()).Take(4))
                .Where(at=>at>=day && at<day+86400000).Distinct().OrderBy(at=>at).Take(288).ToArray();Redraw();
        }
        public void SetTime(long at)
        {
            current=at;
            slider.SetValueWithoutNotify(Mathf.Clamp(at-start,0,span-1));
            progress.sizeDelta=new Vector2((float)(Math.Max(0,Math.Min(span,at-start))*(double)area.rect.width/span),4);
            slider.handleRect.gameObject.SetActive(at>=start && at<start+span);
        }
        void Redraw()
        {
            Redrawing=true;slider.maxValue=span-1;
            long step=Interval(span);int count=(int)((span+step-1)/step);
            if(slider is Drive424ReplaySeekSlider input)input.StepMilliseconds=1000;
            var values=new float[count];
            if(index?.parts!=null)foreach(var part in index.parts)foreach(var point in part.activity??Array.Empty<Drive424RecordingActivity>()) {
                long instant=part.startedAt+point.second*1000L;
                int bin=(int)Math.Floor((instant-start)/(double)step);
                if(bin>=0 && bin<count)values[bin]=Mathf.Max(values[bin],point.close);
            }
            curve.Set(values);
            for(int i=0;i<ticks.Length;i++) {
                long at=start+span*i/(ticks.Length-1);
                ticks[i].text=at==day+86400000?"24:00":DateTimeOffset.FromUnixTimeMilliseconds(at).ToString(span<3600000?"HH:mm:ss":"HH:mm");
            }
            int shown=0;var style=new DrivingMenuStyle();
            foreach(long at in starts) {
                if(at<start || at>=start+span)continue;
                if(shown==markers.Count) {
                    var marker=DrivingMenuStyle.Rect(area,"Race start",0,14,2,8);
                    style.Fill(marker,new Color32(170,183,197,170));markers.Add(marker);
                }
                markers[shown].gameObject.SetActive(true);
                markers[shown++].anchoredPosition=new Vector2((float)((at-start)*(double)area.rect.width/span),-14);
            }
            for(int i=shown;i<markers.Count;i++)markers[i].gameObject.SetActive(false);
            SetTime(current);Redrawing=false;
        }
        public long SelectedTime(float value)=>start+(long)Math.Round(Math.Max(0,Math.Min(span-1,value)));
        static long Interval(long duration)=>Intervals.First(value=>value*Samples>=duration);
        bool Fraction(PointerEventData pointer,out float fraction)
        {
            fraction=0;
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(area,pointer.position,pointer.pressEventCamera,out var local))return false;
            fraction=Mathf.Clamp01((local.x-area.rect.xMin)/area.rect.width);return true;
        }
        void Inspect(PointerEventData pointer)
        {
            if(!Fraction(pointer,out float fraction))return;
            long at=SelectedTime(fraction*(span-1));
            // Markers keep their recorded times; inspection never snaps the playback position.
            long? raceTime=starts.Where(value=>Math.Abs(value-at)<=span*5d/area.rect.width).Select(value=>(long?)value).FirstOrDefault();
            bool race=raceTime.HasValue;
            float width=race?240:108;hoverLabel.sizeDelta=new Vector2(width,28);hoverText.rectTransform.sizeDelta=new Vector2(width,28);
            var position=hoverLabel.anchoredPosition;position.x=Mathf.Clamp(fraction*area.rect.width+20-width*.5f,20,area.rect.width+20-width);hoverLabel.anchoredPosition=position;
            hoverText.text=(race?"Race start · ":"")+DateTimeOffset.FromUnixTimeMilliseconds(raceTime??at).ToString("HH:mm:ss");
        }
        void Range(float first,float last,bool commit)
        {
            selection.gameObject.SetActive(!commit && first!=last);
            selection.anchoredPosition=new Vector2(Mathf.Min(first,last)/span*area.rect.width,60);
            selection.sizeDelta=new Vector2(Mathf.Abs(last-first)/span*area.rect.width,60);
            if(commit && Math.Abs(first-last)>0)SetWindow(SelectedTime(Mathf.Min(first,last)),(long)Math.Abs(last-first));
        }
        public void OnPointerEnter(PointerEventData pointer){inspecting=true;hoverLabel.gameObject.SetActive(true);Inspect(pointer);}
        public void OnPointerExit(PointerEventData pointer){inspecting=false;hoverLabel.gameObject.SetActive(false);}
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
            long selected=Math.Max(day,Math.Min(day+86400000-next,first/1000*1000));
            if(selected==start && next==span)return;
            start=selected;span=next;Redraw();
        }
    }
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class Drive424ReplayScrubber : Graphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();var centre=rectTransform.rect.center;var red=new Color32(255,55,55,255);
            mesh.AddVert(centre,red,Vector2.zero);
            for(int i=0;i<=24;i++) {
                float angle=i*Mathf.PI/12;
                mesh.AddVert(centre+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*6,red,Vector2.zero);
                if(i>0)mesh.AddTriangle(0,i,i+1);
            }
        }
    }
    // A bounded, decorative mesh: no raycasts, requests, or per-frame rebuilding.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class Drive424ReplayActivityCurve : Graphic
    {
        float[] values=Array.Empty<float>();
        public void Set(float[] samples){values=samples;SetVerticesDirty();}
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();if(values.Length==0)return;
            float width=rectTransform.rect.width,height=rectTransform.rect.height;
            int segments=values.Length*4;
            for(int i=0;i<=segments;i++) {
                float position=i*(values.Length-1f)/segments;int bin=(int)position;
                float mix=position-bin;mix=mix*mix*(3-2*mix);
                float value=Mathf.Lerp(values[bin],values[Math.Min(bin+1,values.Length-1)],mix);
                float x=width*i/segments,y=-height+Mathf.Clamp01(value/10)*58;
                mesh.AddVert(new Vector3(x,-height),new Color32(87,124,135,30),Vector2.zero);
                mesh.AddVert(new Vector3(x,y),new Color32(114,157,166,160),Vector2.zero);
                if(i==0)continue;int a=(i-1)*2;
                mesh.AddTriangle(a,a+1,a+3);mesh.AddTriangle(a,a+3,a+2);
            }
        }
    }
}
