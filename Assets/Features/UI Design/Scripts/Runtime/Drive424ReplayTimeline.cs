using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Perrinn.Drive424;
namespace Perrinn424.UI
{
    internal sealed class Drive424ReplayTimeline : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,IPointerMoveHandler,ICancelHandler
    {
        const int Samples=180;
        public const float Height=74,TrackTop=40,TrackHeight=8,LabelTop=52;
        const float TrackCentre=TrackTop+TrackHeight*.5f;
        static readonly long[] Intervals={1000,2000,5000,10000,15000,30000,60000,120000,300000,600000};
        // Whole UTC minutes/hours, independent of activity sampling and exact seeking.
        static readonly long[] LabelIntervals={60000,120000,300000,600000,900000,1800000,3600000,7200000,10800000,21600000};
        Slider slider;
        RectTransform area,hoverLabel,selection,progress,hoverDot;
        Text hoverText;
        Text[] ticks;
        Drive424ReplayActivityBars activity;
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
            var graph=DrivingMenuStyle.Rect(area,"Recorded activity",0,0,area.rect.width,38);
            activity=graph.gameObject.AddComponent<Drive424ReplayActivityBars>();activity.raycastTarget=false;
            graph.SetAsFirstSibling();
            progress=(RectTransform)area.Find("Progress");
            hoverDot=DrivingMenuStyle.Rect(area,"Seek preview",0,TrackCentre,12,12);
            hoverDot.pivot=new Vector2(.5f,.5f);
            var preview=hoverDot.gameObject.AddComponent<Drive424ReplayScrubber>();
            preview.color=new Color32(243,207,90,255);preview.raycastTarget=false;
            hoverDot.gameObject.SetActive(false);
            selection=DrivingMenuStyle.Rect(area,"Zoom range",0,0,0,Height);style.Fill(selection,new Color32(203,212,222,35));
            hoverLabel=DrivingMenuStyle.Rect(root,"Inspected time label",0,-40,124,32);
            var tooltip=hoverLabel.gameObject.AddComponent<Drive424ReplayTooltipSurface>();
            tooltip.color=new Color32(39,49,57,255);tooltip.raycastTarget=false;
            hoverText=style.Label(hoverLabel,"",10,0,104,32,20,Color.white,FontStyle.Bold,TextAnchor.MiddleCenter);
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
                .Concat(data?.overview?.raceStarts??Array.Empty<long>())
                .Where(at=>at>=day && at<day+86400000).Distinct().OrderBy(at=>at).Take(288).ToArray();Redraw();
        }
        public void SetTime(long at)
        {
            current=at;
            slider.SetValueWithoutNotify(Mathf.Clamp(at-start,0,span-1));
            progress.sizeDelta=new Vector2((float)(Math.Max(0,Math.Min(span,at-start))*(double)area.rect.width/span),progress.sizeDelta.y);
            slider.handleRect.gameObject.SetActive(at>=start && at<start+span);
        }
        void Redraw()
        {
            Redrawing=true;slider.maxValue=span-1;
            long nominalStep=Interval(span);int count=(int)((span+nominalStep-1)/nominalStep);
            // Partition the whole visible window, including its last cell, into equal time intervals.
            double step=span/(double)count;
            if(slider is Drive424ReplaySeekSlider input)input.StepMilliseconds=1000;
            var values=new float[count];
            if(index?.overview?.activity!=null)foreach(var point in index.overview.activity) {
                long instant=day+point.second*1000L;
                if(Array.IndexOf(index.detailedHours??Array.Empty<long>(),instant/3600000*3600000)>=0)continue;
                int first=Math.Max(0,(int)Math.Floor((instant-start)/(double)step));
                int last=Math.Min(count-1,(int)Math.Ceiling((instant+600000-start)/(double)step)-1);
                for(int bin=first;bin<=last;bin++)values[bin]=Mathf.Max(values[bin],point.close);
            }
            if(index?.parts!=null)foreach(var part in index.parts)foreach(var point in part.activity??Array.Empty<Drive424RecordingActivity>()) {
                long instant=part.startedAt+point.second*1000L;
                int bin=(int)Math.Floor((instant-start)/(double)step);
                if(bin>=0 && bin<count)values[bin]=Mathf.Max(values[bin],point.close);
            }
            activity.Set(values,1f/count);
            RedrawLabels();
            int shown=0;var style=new DrivingMenuStyle();
            foreach(long at in starts) {
                if(at<start || at>=start+span)continue;
                if(shown==markers.Count) {
                    var marker=DrivingMenuStyle.Rect(area,"Race start",0,TrackTop+TrackHeight,2,4);
                    style.Fill(marker,new Color32(170,183,197,170));markers.Add(marker);
                }
                markers[shown].gameObject.SetActive(true);
                markers[shown++].anchoredPosition=new Vector2((float)((at-start)*(double)area.rect.width/span),-(TrackTop+TrackHeight));
            }
            for(int i=shown;i<markers.Count;i++)markers[i].gameObject.SetActive(false);
            SetTime(current);Redrawing=false;
        }
        void RedrawLabels()
        {
            // Keep at most five well-separated labels, aligned to the clock rather than the window edges.
            long step=LabelIntervals.First(value=>value*(ticks.Length-1)>=span);
            long first=day+((start-day+step-1)/step)*step;
            for(int i=0;i<ticks.Length;i++) {
                long at=first+i*step;
                bool visible=at<=start+span;
                ticks[i].gameObject.SetActive(visible);
                if(!visible)continue;
                ticks[i].text=at==day+86400000?"24:00":DateTimeOffset.FromUnixTimeMilliseconds(at).ToString("HH:mm");
                float x=(float)((at-start)*(double)area.rect.width/span);
                var rect=ticks[i].rectTransform;
                bool left=x<rect.rect.width*.5f,right=x>area.rect.width-rect.rect.width*.5f;
                rect.pivot=new Vector2(left?0:right?1:.5f,1);
                rect.anchoredPosition=new Vector2(x,rect.anchoredPosition.y);
                ticks[i].alignment=left?TextAnchor.MiddleLeft:right?TextAnchor.MiddleRight:TextAnchor.MiddleCenter;
            }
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
            hoverDot.gameObject.SetActive(true);
            hoverDot.anchoredPosition=new Vector2(fraction*area.rect.width,-TrackCentre);
            long at=SelectedTime(fraction*(span-1));
            // Markers keep their recorded times; inspection never snaps the playback position.
            long? raceTime=starts.Where(value=>Math.Abs(value-at)<=span*5d/area.rect.width).Select(value=>(long?)value).FirstOrDefault();
            bool race=raceTime.HasValue;
            float width=race?268:124;
            hoverLabel.sizeDelta=new Vector2(width,32);hoverText.rectTransform.sizeDelta=new Vector2(width-20,32);
            var position=hoverLabel.anchoredPosition;position.x=Mathf.Clamp(fraction*area.rect.width+20-width*.5f,20,area.rect.width+20-width);hoverLabel.anchoredPosition=position;
            hoverText.text=(race?"Race start · ":"")+DateTimeOffset.FromUnixTimeMilliseconds(raceTime??at).ToString("HH:mm:ss");
        }
        void Range(float first,float last,bool commit)
        {
            selection.gameObject.SetActive(!commit && first!=last);
            selection.anchoredPosition=new Vector2(Mathf.Min(first,last)/span*area.rect.width,0);
            selection.sizeDelta=new Vector2(Mathf.Abs(last-first)/span*area.rect.width,area.rect.height);
            if(commit && Math.Abs(first-last)>0)SetWindow(SelectedTime(Mathf.Min(first,last)),(long)Math.Abs(last-first));
        }
        public void OnPointerEnter(PointerEventData pointer){inspecting=true;hoverLabel.gameObject.SetActive(true);Inspect(pointer);}
        public void OnPointerExit(PointerEventData pointer){inspecting=false;hoverLabel.gameObject.SetActive(false);hoverDot.gameObject.SetActive(false);}
        public void OnPointerMove(PointerEventData pointer){if(inspecting)Inspect(pointer);}
        public void OnCancel(BaseEventData data){OnPointerExit(null);}
        public void SetWindow(long first,long duration)
        {
            long next=Math.Max(300000,Math.Min(86400000,duration/1000*1000));
            // Expand a range below the minimum around its centre, rather than its left edge.
            long centred=(long)Math.Round((first+(duration-next)/2d)/1000)*1000;
            long selected=Math.Max(day,Math.Min(day+86400000-next,centred));
            if(selected==start && next==span)return;
            start=selected;span=next;Redraw();
        }
    }
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class Drive424ReplayScrubber : Graphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();var centre=rectTransform.rect.center;
            mesh.AddVert(centre,color,Vector2.zero);
            for(int i=0;i<=24;i++) {
                float angle=i*Mathf.PI/12;
                mesh.AddVert(centre+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*6,color,Vector2.zero);
                if(i>0)mesh.AddTriangle(0,i,i+1);
            }
        }
    }
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class Drive424ReplayTooltipSurface : Graphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();var rect=rectTransform.rect;
            float radius=Mathf.Min(6,Mathf.Min(rect.width,rect.height)*.5f);
            mesh.AddVert(rect.center,color,Vector2.zero);
            for(int corner=0;corner<4;corner++) {
                var centre=new Vector2(corner==0 || corner==3?rect.xMax-radius:rect.xMin+radius,
                    corner<2?rect.yMax-radius:rect.yMin+radius);
                for(int step=0;step<=6;step++) {
                    float angle=(corner*90+step*15)*Mathf.Deg2Rad;
                    mesh.AddVert(centre+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*radius,color,Vector2.zero);
                }
            }
            for(int i=1;i<mesh.currentVertCount;i++)mesh.AddTriangle(0,i,i==mesh.currentVertCount-1?1:i+1);
        }
    }
    // A bounded, decorative mesh: no raycasts, requests, or per-frame rebuilding.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class Drive424ReplayActivityBars : Graphic
    {
        float[] values=Array.Empty<float>();
        float fraction;
        public void Set(float[] samples,float cellFraction){values=samples;fraction=cellFraction;SetVerticesDirty();}
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();if(values.Length==0)return;
            float width=rectTransform.rect.width,height=rectTransform.rect.height;
            float cell=width*fraction,gap=Mathf.Clamp(cell*.22f,1.5f,3);
            var fill=new Color32(0,132,148,210);
            for(int i=0;i<values.Length;i++) {
                float level=Mathf.Clamp01(values[i]/10);
                if(level<=0)continue;
                // Preserve empty bins, but give every recorded peak a visible baseline.
                float maximum=Mathf.Max(0,height-2);
                float barHeight=Mathf.Lerp(Mathf.Min(6,maximum),maximum,level);
                float left=i*cell+gap*.5f,right=Mathf.Min(width,(i+1)*cell)-gap*.5f;
                if(right<=left)continue;
                int vertex=mesh.currentVertCount;
                mesh.AddVert(new Vector3(left,-height),fill,Vector2.zero);
                mesh.AddVert(new Vector3(left,-height+barHeight),fill,Vector2.zero);
                mesh.AddVert(new Vector3(right,-height+barHeight),fill,Vector2.zero);
                mesh.AddVert(new Vector3(right,-height),fill,Vector2.zero);
                mesh.AddTriangle(vertex,vertex+1,vertex+2);mesh.AddTriangle(vertex,vertex+2,vertex+3);
            }
        }
    }
}
