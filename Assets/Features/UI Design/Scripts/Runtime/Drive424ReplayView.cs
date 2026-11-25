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
        readonly Text time,status,followLabel,count;
        readonly Text playLabel;
        readonly Dropdown date,hours;
        readonly Slider slider;
        readonly RectTransform[] bars=new RectTransform[120];
        readonly Text[] ticks=new Text[5];
        readonly Action<long> seek,selectHour;
        long hour;
        bool setting;
        public Drive424ReplayView(Transform parent,Action toggle,Action<long> seek,Action<long> selectHour,Action close,Action follow)
        {
            this.seek=seek;this.selectHour=selectHour;
            var style=new DrivingMenuStyle();
            root=DrivingMenuStyle.Rect(parent,"Replay timeline",0,0,1872,218);
            root.anchorMin=root.anchorMax=new Vector2(.5f,0);root.pivot=new Vector2(.5f,0);root.anchoredPosition=new Vector2(0,20);
            style.Fill(root,DrivingMenuStyle.Background,true);
            var play=style.Button(root,"Play",20,16,110,48,()=>toggle(),true);playLabel=play.GetComponentInChildren<Text>();
            time=style.Label(root,"",148,16,164,48,26,Color.white);
            date=Dropdown(root,"Recording date",330,16,205,Changed);
            for(int i=0;i<8;i++)date.options.Add(new Dropdown.OptionData(DateTime.UtcNow.Date.AddDays(-i).ToString("dd MMM yyyy")));
            date.RefreshShownValue();
            hours=Dropdown(root,"Recording hour",550,16,128,Changed);
            for(int i=0;i<24;i++)hours.options.Add(new Dropdown.OptionData(i.ToString("00")+":00 UTC"));
            followLabel=style.Button(root,"—",704,16,420,48,()=>follow()).GetComponentInChildren<Text>();
            followLabel.supportRichText=false;
            style.Button(root,"Exit replay",1652,16,200,48,()=>close());
            status=style.Label(root,"",1144,72,708,28,18,DrivingMenuStyle.Muted,alignment:TextAnchor.MiddleRight);
            count=style.Label(root,"",1450,16,180,48,24,Color.white,alignment:TextAnchor.MiddleRight);
            style.Label(root,"Close racing",20,75,250,24,18,DrivingMenuStyle.Muted);
            var graph=DrivingMenuStyle.Rect(root,"Close racing activity",20,104,1832,60);
            for(int i=0;i<bars.Length;i++) {
                bars[i]=DrivingMenuStyle.Rect(graph,"Activity",i*1832f/120,60,1832f/120-3,0);
                bars[i].pivot=new Vector2(0,0);style.Fill(bars[i],DrivingMenuStyle.Highlight);
            }
            var area=DrivingMenuStyle.Rect(root,"Replay time",20,149,1832,44);
            style.Fill(area,Color.clear,true);
            var line=DrivingMenuStyle.Rect(area,"Track",0,20,1832,3);style.Fill(line,DrivingMenuStyle.Line);
            var handleArea=DrivingMenuStyle.Rect(area,"Handle area",0,0,1832,44);
            var handle=DrivingMenuStyle.Rect(handleArea,"Handle",0,14,16,16);style.Fill(handle,DrivingMenuStyle.Accent,true);
            slider=area.gameObject.AddComponent<Slider>();slider.handleRect=handle;slider.targetGraphic=handle.GetComponent<Image>();
            slider.minValue=0;slider.maxValue=3599999;slider.wholeNumbers=true;
            slider.onValueChanged.AddListener(value=>{if(!setting)this.seek(hour+(long)value);});
            for(int i=0;i<5;i++)ticks[i]=style.Label(root,"—",20+i*438,189,110,24,18,DrivingMenuStyle.Muted);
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
            selectHour(day.ToUnixTimeMilliseconds()+hours.value*3600000L);
        }
        public void SetHour(long selected,Drive424RecordingIndex index)
        {
            hour=selected;setting=true;
            var instant=DateTimeOffset.FromUnixTimeMilliseconds(hour).UtcDateTime;
            date.SetValueWithoutNotify(Mathf.Clamp((int)(DateTime.UtcNow.Date-instant.Date).TotalDays,0,7));date.RefreshShownValue();
            hours.SetValueWithoutNotify(instant.Hour);hours.RefreshShownValue();
            var values=new float[120];
            foreach(var part in index.parts)foreach(var point in part.activity??new Drive424RecordingActivity[0]) {
                int bin=(int)((part.startedAt-hour)/30000)+point.second/30;
                if(bin>=0 && bin<120)values[bin]=Mathf.Max(values[bin],point.close);
            }
            for(int i=0;i<120;i++)bars[i].sizeDelta=new Vector2(bars[i].sizeDelta.x,Mathf.Clamp01(values[i]/10)*58);
            for(int i=0;i<5;i++)ticks[i].text=instant.AddMinutes(i*15).ToString("HH:mm");
            setting=false;
        }
        public void Tick(long at,bool playing,string followed,int cars)
        {
            if(root.parent is RectTransform parent)root.localScale=Vector3.one*Mathf.Min(1,Mathf.Max(1,parent.rect.width-40)/1872f);
            time.text=DateTimeOffset.FromUnixTimeMilliseconds(at).ToString("HH:mm:ss");
            count.text=cars+(cars==1?" car":" cars");
            playLabel.text=playing?"Pause":"Play";
            followLabel.text=followed.Length>30?followed.Substring(0,29)+"…":followed;
            setting=true;slider.SetValueWithoutNotify(Mathf.Clamp(at-hour,0,3599999));setting=false;
        }
        public void Status(string message){status.text=message;}
        public void Dispose(){if(root)UnityEngine.Object.Destroy(root.gameObject);}
    }
}
