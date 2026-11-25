using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using Perrinn.Drive424;
namespace Perrinn424.UI
{
    internal sealed class Drive424ReplayView : IDisposable
    {
        readonly RectTransform root;
        readonly Text time;
        readonly Text playLabel;
        readonly Dropdown date;
        string feedback="";
        readonly Slider slider;
        readonly Drive424ReplayTimeline timeline;
        readonly RectTransform[] bars=new RectTransform[Drive424ReplayTimeline.MaximumBars];
        readonly Text[] ticks=new Text[5];
        readonly Action<long> seek,selectHour;
        long hour;
        bool setting;
        public Drive424ReplayView(Transform parent,Action toggle,Action<long> seek,Action<long> selectHour,Action close)
        {
            this.seek=seek;this.selectHour=selectHour;
            var style=new DrivingMenuStyle();
            root=DrivingMenuStyle.Rect(parent,"Replay timeline",0,0,1872,218);
            root.anchorMin=root.anchorMax=new Vector2(.5f,0);root.pivot=new Vector2(.5f,0);root.anchoredPosition=new Vector2(0,20);
            style.Fill(root,DrivingMenuStyle.Background,true);
            style.Button(root,"‹ 10s",20,16,100,48,()=>this.seek(CurrentTime-10000));
            var play=style.Button(root,"Play",132,16,142,48,()=>toggle(),true);playLabel=play.GetComponentInChildren<Text>();
            style.Button(root,"10s ›",286,16,100,48,()=>this.seek(CurrentTime+10000));
            time=style.Label(root,"",408,16,164,48,26,Color.white);
            date=Dropdown(root,"Recording date",594,16,230,Changed);
            for(int i=0;i<=Drive424ReplayRuntime.RetentionDays;i++)date.options.Add(new Dropdown.OptionData(DateTime.UtcNow.Date.AddDays(-i).ToString("dd MMM yyyy")));
            date.RefreshShownValue();
            style.Button(root,"Exit replay",1652,16,200,48,()=>close());
            var graph=DrivingMenuStyle.Rect(root,"Close racing activity",20,104,1832,60);
            for(int i=0;i<bars.Length;i++) {
                bars[i]=DrivingMenuStyle.Rect(graph,"Activity",i*1832f/bars.Length,60,1832f/bars.Length-1.5f,0);
                bars[i].pivot=new Vector2(0,0);style.Fill(bars[i],DrivingMenuStyle.Highlight);
            }
            var area=DrivingMenuStyle.Rect(root,"Replay time",20,104,1832,89);
            style.Fill(area,Color.clear,true);
            var line=DrivingMenuStyle.Rect(area,"Track",0,65,1832,2);style.Fill(line,DrivingMenuStyle.Line);
            var handleArea=DrivingMenuStyle.Rect(area,"Handle area",0,0,1832,89);
            var handle=DrivingMenuStyle.Rect(handleArea,"Handle",0,0,20,44);style.Fill(handle,Color.clear,true);
            handle.anchorMin=handle.anchorMax=new Vector2(0,.5f);handle.pivot=new Vector2(.5f,.5f);
            var playhead=DrivingMenuStyle.Rect(handle,"Playhead",9,-22,2,89);style.Fill(playhead,DrivingMenuStyle.Accent);
            slider=area.gameObject.AddComponent<Drive424ReplaySeekSlider>();slider.handleRect=handle;slider.targetGraphic=handle.GetComponent<Image>();
            slider.minValue=0;slider.maxValue=86399999;slider.wholeNumbers=true;
            slider.onValueChanged.AddListener(value=>{if(!setting && !timeline.Redrawing)this.seek(timeline.SelectedTime(value));});
            for(int i=0;i<5;i++)ticks[i]=style.Label(root,"—",20+i*438,189,130,24,18,DrivingMenuStyle.Muted);
            timeline=area.gameObject.AddComponent<Drive424ReplayTimeline>();timeline.Configure(slider,bars,ticks,root);

        }
        Dropdown Dropdown(Transform parent,string name,float x,float y,float width,UnityAction<int> changed)
        {
            var obj=DefaultControls.CreateDropdown(new DefaultControls.Resources());obj.name=name;
            var rect=(RectTransform)obj.transform;rect.SetParent(parent,false);
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(width,48);
            var dropdown=obj.GetComponent<Dropdown>();dropdown.options.Clear();dropdown.onValueChanged.AddListener(changed);
            foreach(var text in obj.GetComponentsInChildren<Text>(true)){text.font=Resources.GetBuiltinResource<Font>("Arial.ttf");text.fontSize=22;text.color=Color.white;}
            foreach(var image in obj.GetComponentsInChildren<Image>(true))image.color=DrivingMenuStyle.ButtonColor;
            dropdown.colors=new ColorBlock {normalColor=Color.white,highlightedColor=new Color32(150,255,255,255),pressedColor=Color.white,selectedColor=Color.white,disabledColor=Color.gray,colorMultiplier=1,fadeDuration=.1f};
            return dropdown;
        }
        void Changed(int value)
        {
            if(setting)return;
            var day=new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-date.value),TimeSpan.Zero);
            selectHour(day.ToUnixTimeMilliseconds());
        }
        public void SetHour(long selected,Drive424RecordingIndex index)
        {
            hour=selected;setting=true;
            var instant=DateTimeOffset.FromUnixTimeMilliseconds(hour).UtcDateTime;
            date.SetValueWithoutNotify(Mathf.Clamp((int)(DateTime.UtcNow.Date-instant.Date).TotalDays,0,Drive424ReplayRuntime.RetentionDays));date.RefreshShownValue();
            timeline.SetDay(hour,index);
            setting=false;
        }
        long CurrentTime;
        public void Tick(long at,bool playing,string followed,int cars)
        {
            if(root.parent is RectTransform parent)root.localScale=Vector3.one*Mathf.Min(1,Mathf.Max(1,parent.rect.width-40)/1872f);
            time.text=DateTimeOffset.FromUnixTimeMilliseconds(at).ToString("HH:mm:ss");
            CurrentTime=at;
            playLabel.text=feedback.Length>0?feedback:playing?"Pause":"Play";
            setting=true;timeline.SetTime(at);setting=false;
        }
        public void Status(string message)
        {
            feedback=string.IsNullOrEmpty(message)?"":message.StartsWith("Loading")?"Loading…":"Unavailable";
            playLabel.color=feedback=="Unavailable"?new Color32(220,140,140,255):Color.white;
        }
        public void Dispose(){if(root)UnityEngine.Object.Destroy(root.gameObject);}
    }
}
