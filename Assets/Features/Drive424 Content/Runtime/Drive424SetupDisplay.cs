using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Perrinn424.UI;
namespace Perrinn.Drive424
{
    // A read-only child of the existing traffic canvas, including its desktop and world-space VR mounts.
    public sealed class Drive424SetupDisplay
    {
        sealed class Row { public RectTransform Root; public Text Name, Value; }
        readonly RectTransform root;
        readonly Text title;
        readonly Drive424SetupReader reader;
        readonly List<Row> pool=new List<Row>();
        Material material;
        public float Height { get; private set; }
        public Drive424SetupDisplay(Transform parent,Perrinn424CarController car) {
            reader=new Drive424SetupReader(car);
            root=Rect(parent,"Car setup changes",0,0,Drive424TrafficDisplay.PanelWidth,32);
            var fill=root.gameObject.AddComponent<Image>();fill.color=DrivingMenuStyle.Background;fill.raycastTarget=false;
            title=Text(root,"Car setup",12,7,Drive424TrafficDisplay.PanelWidth-24,22,15,TextAnchor.MiddleLeft);
            title.color=new Color32(169,183,197,255);
        }
        public void Refresh() {
            int count=0;float y=32;
            if (!reader.Capture()) { title.text="Setup unavailable";HideFrom(0);Height=34;root.sizeDelta=new Vector2(root.sizeDelta.x,Height);return; }
            var defaults=reader.Car.GetComponent<Drive424DefaultSetup>();
            string defaultColour=defaults && defaults.Data!=null?defaults.Data.colourId:"white";
            if(reader.ColourId!=defaultColour) {
                y+=Set(count++,"Car colour",ColourName(reader.ColourId),ColourName(defaultColour),y);
            }
            for(int i=0;i<Drive424SetupCatalogue.All.Length;i++) {
                var entry=Drive424SetupCatalogue.All[i];float value=reader.Values[i];
                float baseline=defaults?defaults.Default(entry.Id,entry.Default):entry.Default;
                if(!float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value-baseline)<=Math.Max(.0001f,Math.Abs(baseline)*.000001f))continue;
                y+=Set(count++,entry.Name,entry.Format(value)+entry.Unit,entry.Format(baseline),y);
            }
            HideFrom(count);
            title.text=count==0?"Default setup":"Car setup · "+count;
            Height=count==0?34:y+8;
            root.sizeDelta=new Vector2(root.sizeDelta.x,Height);
        }
        static string ColourName(string id)=>id.StartsWith("#")?id:char.ToUpperInvariant(id[0])+id.Substring(1);
        float Set(int index,string name,string value,string baseline,float y) {
            while(pool.Count<=index) {
                var rowRoot=Rect(root,"Setup parameter",12,0,Drive424TrafficDisplay.PanelWidth-24,26);
                var row=new Row {Root=rowRoot,Name=Text(rowRoot,"Parameter",0,0,178,26,16,TextAnchor.UpperLeft),
                    Value=Text(rowRoot,"Applied value",184,0,Drive424TrafficDisplay.PanelWidth-208,26,16,TextAnchor.UpperRight)};
                row.Value.supportRichText=true;pool.Add(row);
            }
            var item=pool[index];item.Root.gameObject.SetActive(true);item.Name.text=name;
            item.Value.text="<color=#E5C477>"+value+"</color> <color=#A9B7C5>("+baseline+")</color>";
            float height=Mathf.Max(26,item.Name.preferredHeight+6,item.Value.preferredHeight+6);
            item.Root.anchoredPosition=new Vector2(12,-y);item.Root.sizeDelta=new Vector2(item.Root.sizeDelta.x,height);
            item.Name.rectTransform.sizeDelta=new Vector2(178,height);item.Value.rectTransform.sizeDelta=new Vector2(item.Value.rectTransform.sizeDelta.x,height);
            return height;
        }
        void HideFrom(int count) {for(int i=count;i<pool.Count;i++)pool[i].Root.gameObject.SetActive(false);}
        public void Place(float x,float y) {root.anchoredPosition=new Vector2(x,-y);}
        public void SetMaterial(Material value) {
            material=value;
            foreach(var graphic in root.GetComponentsInChildren<Graphic>(true))graphic.material=value;
        }
        Text Text(Transform parent,string name,float x,float y,float width,float height,int size,TextAnchor alignment) {
            var text=Rect(parent,name,x,y,width,height).gameObject.AddComponent<Text>();
            text.font=Resources.GetBuiltinResource<Font>("Arial.ttf");text.fontSize=size;text.alignment=alignment;
            text.color=new Color32(231,237,242,255);text.horizontalOverflow=HorizontalWrapMode.Wrap;
            text.verticalOverflow=VerticalWrapMode.Overflow;text.raycastTarget=false;text.material=material;return text;
        }
        static RectTransform Rect(Transform parent,string name,float x,float y,float width,float height) {
            var go=new GameObject(name,typeof(RectTransform));go.transform.SetParent(parent,false);var rect=(RectTransform)go.transform;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(width,height);return rect;
        }
    }
}
