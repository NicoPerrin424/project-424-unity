using System;
using System.Collections.Generic;
using System.Linq;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
namespace Perrinn424.UI
{
    // One presentation for the desktop overlay and the existing VR pointer/canvas.
    internal sealed class CarSetupView
    {
        public readonly RectTransform Root;public readonly Button Back;
        readonly DrivingMenuStyle style;readonly Material material;
        readonly Drive424CarSetupModel model=new Drive424CarSetupModel();
        readonly RectTransform viewport,content;
        readonly Text status;readonly Button save,revert,assign;
        static readonly Color ErrorColour=new Color32(205,125,125,255);
        Button failedAction;string failedActionName;
        readonly CarSetupAssignments assignments;
        public Transform Page=>assignments.Listening?assignments.Page:Root;
        readonly Dictionary<string,Button> areaButtons=new Dictionary<string,Button>();
        readonly List<Action> refresh=new List<Action>();readonly List<CarSetupPlot> plots=new List<CarSetupPlot>();
        string defaultRevision;string area="overview";bool wasPending;Transform lastSelection;
        Drive424SetupMailbox Mailbox=>model.Car?model.Car.GetComponent<Drive424SetupMailbox>():null;
        bool Busy=>Mailbox && Mailbox.Pending;
        Button[] pageButtons=new Button[0],visibleButtons=new Button[0];
        Graphic[] pageGraphics=new Graphic[0];float lastScroll=float.NaN;
        public bool IsOpen=>Root.gameObject.activeSelf;
        public bool CanDismiss=>!Busy && !assignments.Mode;
        internal bool BackFromAssignment()
        {
            // Capture dialogs handle Escape themselves and suppress shortcuts for the closing frame.
            if (!assignments.Mode) return false;
            assignments.Toggle();
            return true;
        }
        public CarSetupView(DrivingMenuStyle style,Transform parent,UnityAction back,Material material=null) {
            this.style=style;this.material=material;
            Root=DrivingMenuStyle.Rect(parent,"Car setup",0,0,820,800);style.Fill(Root,DrivingMenuStyle.Background,true);
            Back=DrivingMenuBackButton.Create(style,Root,back);
            style.Label(Root,"Car setup",32,24,500,52,28,Color.white);
            var areas=SetupMenuDefinition.Shared.areas;
            float extraRows=Math.Max(0,(areas.Length+3)/4-2)*48;
            for(int i=0;i<areas.Length;i++) {string id=areas[i].id;
                var button=style.Button(Root,areas[i].name,20+i%4*195,112+i/4*48,187,44,()=>Build(id));
                areaButtons.Add(id,button);Compact(button,17);}
            const float actionWidth=252,actionGap=12;
            float actionY=216+extraRows;
            save=style.Button(Root,"Save",20,actionY,actionWidth,44,Save,true);
            revert=style.Button(Root,"Revert to default",20+actionWidth+actionGap,actionY,actionWidth,44,()=>Edit(()=>model.Reset(area),revert));
            assign=style.Button(Root,"Assign buttons",20+2*(actionWidth+actionGap),actionY,actionWidth,44,()=>assignments.Toggle());
            Compact(save,18);Compact(revert,18);Compact(assign,18);
            assignments=Root.gameObject.AddComponent<CarSetupAssignments>();assignments.Initialize(style,Refresh);
            status=style.Label(Root,"",20,263+extraRows,730,40,17,DrivingMenuStyle.Muted);
            viewport=DrivingMenuStyle.Rect(Root,"Setup viewport",20,306+extraRows,744,466-extraRows);
            style.Fill(viewport,DrivingMenuStyle.Background,true);
            // VR graphics are clipped below in menu-local coordinates. The desktop
            // screen-space mask must not also cull a moving world-space canvas.
            if(material==null)viewport.gameObject.AddComponent<RectMask2D>();
            content=DrivingMenuStyle.Rect(viewport,"Setup page",0,0,744,0);
            if(material==null) {
                var scroll=viewport.gameObject.AddComponent<ScrollRect>();scroll.viewport=viewport;scroll.content=content;
                scroll.horizontal=false;scroll.movementType=ScrollRect.MovementType.Clamped;scroll.scrollSensitivity=40;
            }
            style.Button(Root,"↑",774,306+extraRows,36,56,()=>Move(-260));style.Button(Root,"↓",774,716,36,56,()=>Move(260));
            var saveColors=save.colors;
            saveColors.normalColor=SetupMenuDefinition.Shared.Accent;
            saveColors.highlightedColor=saveColors.selectedColor=Color.Lerp(saveColors.normalColor,Color.white,.14f);
            saveColors.pressedColor=Color.Lerp(saveColors.normalColor,DrivingMenuStyle.Background,.12f);
            saveColors.disabledColor=Color.Lerp(saveColors.normalColor,DrivingMenuStyle.Background,.25f);
            save.colors=saveColors;save.targetGraphic.color=Color.white;RefreshPresentation();
            pageButtons=Root.GetComponentsInChildren<Button>();visibleButtons=pageButtons;
            Root.gameObject.SetActive(false);
        }
        static void Compact(Button button,int size) {
            var label=button.GetComponentInChildren<Text>();float density=label.fontSize/23f;
            label.fontSize=Mathf.RoundToInt(size*density);label.horizontalOverflow=HorizontalWrapMode.Wrap;
        }
        public void Open() {
            ClearFailure();
            var car=Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
            assignments.Bind(car);
            bool loaded=model.Car==car && model.Values.Count>0?model.RefreshRunning():model.Load(car);
            if(!loaded){Root.gameObject.SetActive(true);Build(area);status.text=model.Error;status.color=ErrorColour;return;}
            defaultRevision=model.DefaultRevision;Root.gameObject.SetActive(true);Build(area);
            status.text="";
        }
        void Move(float amount) {float y=Mathf.Clamp(content.anchoredPosition.y+amount,0,Mathf.Max(0,content.sizeDelta.y-viewport.rect.height));content.anchoredPosition=new Vector2(0,y);}
        public Button[] Buttons=>assignments.Listening?assignments.Page.GetComponentsInChildren<Button>():visibleButtons;
        bool InViewport(Transform target) {
            if(!target.IsChildOf(content))return true;
            // Avoid a world-space round trip: at circuit coordinates, float
            // cancellation can move a control exactly on the top edge outside.
            var rect=target as RectTransform;if(!rect)return false;
            Matrix4x4 local=Matrix4x4.identity;Transform current=target;
            for(int depth=0;current!=viewport && current!=null && depth<16;depth++) {
                local=Matrix4x4.TRS(current.localPosition,current.localRotation,current.localScale)*local;
                current=current.parent;
            }
            if(current!=viewport)return false;
            var bounds=rect.rect;
            float min=float.PositiveInfinity,max=float.NegativeInfinity;
            for(int i=0;i<4;i++) {
                float y=local.MultiplyPoint3x4(new Vector3(i%2==0?bounds.xMin:bounds.xMax,i<2?bounds.yMin:bounds.yMax)).y;
                min=Mathf.Min(min,y);max=Mathf.Max(max,y);
            }
            const float edgeTolerance=.01f;
            return min>=-viewport.rect.height-edgeTolerance && max<=edgeTolerance;
        }
        void Clip() {
            if(lastScroll==content.anchoredPosition.y)return;lastScroll=content.anchoredPosition.y;
            visibleButtons=pageButtons.Where(b=>b && InViewport(b.transform)).ToArray();
            if(material!=null)foreach(var graphic in pageGraphics)if(graphic)graphic.enabled=InViewport(graphic.transform);
        }
        public void RefreshPresentation(Button hovered=null) {
            assignments?.RefreshPresentation(hovered,material!=null);
            foreach(var entry in areaButtons) {
                var button=entry.Value;bool active=entry.Key==area;
                Color normal=active?SetupMenuDefinition.Shared.Accent:DrivingMenuStyle.ButtonColor;
                var colors=button.colors;colors.normalColor=normal;
                colors.highlightedColor=colors.selectedColor=Color.Lerp(normal,Color.white,.14f);
                colors.pressedColor=Color.Lerp(normal,DrivingMenuStyle.Background,.12f);
                button.colors=colors;
                button.targetGraphic.color=material==null?Color.white:hovered==button?colors.highlightedColor:normal;
                button.GetComponentInChildren<Text>().color=active?SetupMenuDefinition.Shared.AccentInk:Color.white;
            }
            var assignColors=assign.colors;
            Color assignNormal=assignments.Mode?DrivingMenuStyle.Highlight:DrivingMenuStyle.ButtonColor;
            assignColors.normalColor=assignNormal;assignColors.highlightedColor=assignColors.selectedColor=Color.Lerp(assignNormal,Color.white,.14f);
            assign.colors=assignColors;
            assign.targetGraphic.color=material==null?Color.white:hovered==assign?assignColors.highlightedColor:assignNormal;
            revert.GetComponentInChildren<Text>().color=assignments.Mode?Color.gray:Color.white;
            save.GetComponentInChildren<Text>().color=assignments.Mode?Color.gray:SetupMenuDefinition.Shared.AccentInk;
            if(failedAction)failedAction.GetComponentInChildren<Text>().color=ErrorColour;
            if(SaveFailed)save.GetComponentInChildren<Text>().color=ErrorColour;
            if(material!=null)save.targetGraphic.color=!save.interactable?save.colors.disabledColor:
                hovered==save?save.colors.highlightedColor:save.colors.normalColor;
        }
        public void Tick() {
            if(!IsOpen)return;
            if(defaultRevision!=model.DefaultRevision && !Busy && model.RefreshRunning()) {
                defaultRevision=model.DefaultRevision;foreach(var action in refresh)action();foreach(var plot in plots)plot.SetVerticesDirty();
            }
            assignments.Tick();
            if(material==null && EventSystem.current) {
                var selected=EventSystem.current.currentSelectedGameObject?.transform;
                if(selected!=lastSelection){lastSelection=selected;
                    if(selected && selected.IsChildOf(content) && !InViewport(selected)) {
                        var bounds=RectTransformUtility.CalculateRelativeRectTransformBounds(viewport,selected);Move(-bounds.center.y-viewport.rect.height*.5f);
                    }
                }
            }
            Clip();
            if(model.Values.Count==0){save.interactable=revert.interactable=false;RefreshPresentation();return;}
            assign.interactable=assignments.Available && !Busy && !assignments.Listening;
            assign.GetComponentInChildren<Text>().text=assignments.Mode?"✓ Done assigning":"Assign buttons";
            foreach(var button in areaButtons.Values)button.interactable=!assignments.Listening;
            Back.interactable=!assignments.Listening;
            if(wasPending!=Busy){wasPending=Busy;foreach(var action in refresh)action();}
            revert.interactable=!Busy && !assignments.Mode && (area=="overview"?model.Colour!=model.DefaultColour:SetupMenuDefinition.Shared.parameters.Any(p=>p.area==area && p.live && Math.Abs(model.Values[p.id]-model.Default(p))>.0001));
            var mailbox=model.Car?model.Car.GetComponent<Drive424SetupMailbox>():null;
            save.interactable=model.CanApply && mailbox && !mailbox.Pending && !assignments.Mode;RefreshPresentation();
            status.color=DrivingMenuStyle.Muted;
            if(assignments.Mode)status.text=assignments.Error??"Select + or − to assign a button.";
            else if(assignments.Error!=null)status.text=assignments.Error;
            else if(mailbox && mailbox.Status=="PERRINN defaults unavailable."){status.text=mailbox.Status;status.color=ErrorColour;}
            else status.text="";
            save.GetComponentInChildren<Text>().text=Busy
                ? mailbox.Status!=null && mailbox.Status.StartsWith("Waiting")?"Waiting…":"Saving…"
                : SaveFailed?mailbox && mailbox.Status!=null && mailbox.Status.StartsWith("Save not confirmed")?"Save unconfirmed":"Save failed"
                : mailbox && mailbox.Status=="Setup saved"?"Saved":mailbox?"Save":"Save unavailable";
        }
        bool SaveFailed=>failedAction==save || (Mailbox && !Busy && !string.IsNullOrEmpty(Mailbox.Status) && Mailbox.Status!="Setup saved" && Mailbox.Status!="PERRINN defaults unavailable.");
        void ClearFailure() {
            if(failedAction){failedAction.name=failedActionName;failedAction.GetComponentInChildren<Text>().color=Color.white;}
            failedAction=null;
        }
        void Fail(Button button) {
            failedAction=button;failedActionName=button.name;button.name+=" unavailable";
        }
        void Edit(Action action,Button button) {
            if(Busy || assignments.Mode)return;
            ClearFailure();Mailbox?.ClearStatus();status.text="";
            // Include changes made through shortcuts since this page was opened.
            model.RefreshRunning();action();
            if(!model.Apply())Fail(button);
            Refresh();
        }
        void Save() {
            var mailbox=Mailbox;
            if(!mailbox || mailbox.Pending || assignments.Mode)return;
            ClearFailure();mailbox.ClearStatus();
            // Recheck application before requesting the existing account save.
            model.RefreshRunning();
            if(!model.Apply()){Fail(save);Refresh();return;}
            mailbox.Save(model.Data(),model.Colour);Tick();
        }
        void Refresh(){foreach(var action in refresh)action();foreach(var plot in plots)plot.SetVerticesDirty();Tick();}
        void Build(string id) {
            area=id;RefreshPresentation();refresh.Clear();plots.Clear();
            for(int i=content.childCount-1;i>=0;i--){var child=content.GetChild(i).gameObject;child.SetActive(false);if(Application.isPlaying)UnityEngine.Object.Destroy(child);else UnityEngine.Object.DestroyImmediate(child);}
            if(model.Values.Count==0){pageButtons=Root.GetComponentsInChildren<Button>();visibleButtons=pageButtons;content.sizeDelta=new Vector2(744,0);return;}
            content.anchoredPosition=Vector2.zero;float y=0;
            var definition=SetupMenuDefinition.Shared;
            var graphs=definition.graphs.Where(g=>g.area==area).ToArray();
            var parameters=definition.parameters.Where(p=>p.area==area).ToArray();
            bool paired=parameters.Any(p=>!string.IsNullOrEmpty(p.pairKey));
            bool side=graphs.Length>0 && !paired && area!="driving";
            if(side) {for(int i=0;i<graphs.Length;i++)Graph(graphs[i],442,i*260,294);}
            else {for(int i=0;i<graphs.Length;i++)Graph(graphs[i],i%2*378,(i/2)*260,366);y=((graphs.Length+1)/2)*260;}
            if(area=="overview") {
                var label=style.Label(content,"Car colour",0,y,700,36,20,Color.white);
                refresh.Add(()=>label.text="Car colour  "+(definition.colours.FirstOrDefault(c=>c.id==model.Colour)?.name??model.Colour)+(model.Colour==model.DefaultColour?"":" ("+(definition.colours.FirstOrDefault(c=>c.id==model.DefaultColour)?.name??model.DefaultColour)+")"));y+=48;
                Button less=null,more=null;
                less=style.Button(content,"−",310,y-48,36,44,()=>Colour(-1,less));
                more=style.Button(content,"+",502,y-48,36,44,()=>Colour(1,more));
                Binding(less,"carColour",-1);Binding(more,"carColour",1);
                refresh.Add(()=>less.interactable=more.interactable=!Busy && !assignments.Listening);
                for(int i=0;i<definition.colours.Length;i++) {var c=definition.colours[i];
                    Button button=null;
                    button=style.Button(content,c.name,i%4*180,y+i/4*50,168,44,()=>Edit(()=>model.SetColour(c.id),button));
                    refresh.Add(()=>button.interactable=!Busy && !assignments.Mode);
                    Compact(button,18);button.GetComponentInChildren<Text>().alignment=TextAnchor.MiddleRight;
                    if(ColorUtility.TryParseHtmlString(c.hex,out var color))style.Fill(DrivingMenuStyle.Rect(button.transform,"Paint",12,12,20,20),color);
                    var selected=style.Fill(DrivingMenuStyle.Rect(button.transform,"Selected colour",0,0,4,44),definition.Accent);
                    refresh.Add(()=>selected.enabled=model.Colour==c.id);}
                y+=150;
            }
            if(area=="driving") {
                for(int panel=0;panel<2;panel++) {
                    var fields=definition.panels[panel].ids;
                    for(int i=0;i<fields.Length;i++) {
                        var parameter=parameters.First(p=>p.id==fields[i]);float x=panel*378;
                        style.Label(content,parameter.name,x,y+i*50,145,44,17,Color.white);
                        Control(parameter,x+148,y+i*50,208);
                    }
                }
                y+=definition.panels.Take(2).Max(p=>p.ids.Length)*50+16;
                foreach(var key in definition.panels[2].ids) {
                    var parameter=parameters.First(p=>p.id==key);style.Label(content,parameter.name,0,y,300,44,18,Color.white);
                    Control(parameter,310,y,228);y+=50;
                }
                parameters=new SetupMenuParameter[0];
            }
            var seen=new HashSet<string>();string group=null;
            foreach(var d in parameters) {
                if(!string.IsNullOrEmpty(d.group) && d.group!=group){group=d.group;style.Label(content,group,0,y,730,34,20,DrivingMenuStyle.Muted);y+=40;}
                if(!string.IsNullOrEmpty(d.pairKey)) {
                    if(!seen.Add(d.pairKey))continue;
                    var pair=parameters.Where(p=>p.pairKey==d.pairKey).OrderBy(p=>p.axle=="Front"?0:1).ToArray();
                    if(seen.Count==1){style.Label(content,"Front",310,y,196,30,17,DrivingMenuStyle.Muted,FontStyle.Normal,TextAnchor.MiddleCenter);style.Label(content,"Rear",530,y,196,30,17,DrivingMenuStyle.Muted,FontStyle.Normal,TextAnchor.MiddleCenter);y+=34;}
                    string name=d.name.Replace("Front ","").Replace("Rear ","").Replace(" · front","").Replace(" · rear","");
                    style.Label(content,name,0,y,290,44,18,Color.white);for(int i=0;i<pair.Length;i++)Control(pair[i],310+i*220,y,196);
                } else {style.Label(content,d.name,0,y,side?218:300,44,18,Color.white);Control(d,side?220:310,y,side?208:228);}
                y+=50;
            }
            y=Mathf.Max(y,side?graphs.Length*260:0);
            if(area=="driving"){style.Label(content,definition.inputNote,0,y,730,50,17,DrivingMenuStyle.Muted);y+=60;}
            foreach(string paragraph in definition.areas.First(a=>a.id==area).explanations) {
                var text=style.Label(content,paragraph,0,y,730,200,17,DrivingMenuStyle.Muted);
                text.horizontalOverflow=HorizontalWrapMode.Wrap;float height=Mathf.Max(35,text.preferredHeight+12);text.rectTransform.sizeDelta=new Vector2(text.rectTransform.sizeDelta.x,height);y+=height;
            }
            content.sizeDelta=new Vector2(744,y+16);
            pageButtons=Root.GetComponentsInChildren<Button>();pageGraphics=content.GetComponentsInChildren<Graphic>();lastScroll=float.NaN;Refresh();
        }
        void Control(SetupMenuParameter d,float x,float y,float width) {
            Button minus=null,plus=null;
            minus=style.Button(content,"−",x,y,36,44,()=>{if(assignments.Mode)assignments.Open(d.id,-1,d.name);else Edit(()=>model.Step(d,-1),minus);},repeat:true);
            var value=style.Label(content,"",x+40,y,width-80,44,17,Color.white,FontStyle.Normal,TextAnchor.MiddleCenter);
            plus=style.Button(content,"+",x+width-36,y,36,44,()=>{if(assignments.Mode)assignments.Open(d.id,1,d.name);else Edit(()=>model.Step(d,1),plus);},repeat:true);
            string controlName=string.IsNullOrEmpty(d.accessibleName)?(string.IsNullOrEmpty(d.axle)?d.name:d.axle+" "+d.name):d.accessibleName;
            minus.gameObject.name="Decrease "+controlName;plus.gameObject.name="Increase "+controlName;
            foreach(var button in new[]{minus,plus})((CarSetupStepButton)button).CanRepeat=
                ()=>!Busy && !assignments.Mode && !failedAction && model.CanApply && InViewport(button.transform);
            if(d.live){Binding(minus,d.id,-1);Binding(plus,d.id,1);}
            refresh.Add(()=>{float current=model.Values[d.id];bool changed=Math.Abs(current-model.Default(d))>.0001;
                value.text=d.Format(current)+d.unit+(changed?" ("+d.Format(model.Default(d))+")":"");value.color=changed?SetupMenuDefinition.Shared.Accent:Color.white;
                minus.interactable=!Busy && !assignments.Listening && d.live && (assignments.Mode || current>d.min);plus.interactable=!Busy && !assignments.Listening && d.live && (assignments.Mode || current<d.max);});
        }
        void Colour(int direction,Button button) {
            if(assignments.Mode){assignments.Open("carColour",direction,"Car colour");return;}
            Edit(()=>{
                var colours=SetupMenuDefinition.Shared.colours;int index=Array.FindIndex(colours,c=>c.id==model.Colour);
                model.SetColour(colours[(Math.Max(0,index)+direction+colours.Length)%colours.Length].id);
            },button);
        }
        void Binding(Button button,string id,int direction) {
            var label=button.GetComponentInChildren<Text>();
            var markObject=DrivingMenuStyle.Rect(button.transform,"Assignment status",0,0,36,44).gameObject;
            var graphic=markObject.AddComponent<SetupBindingGraphic>();graphic.material=material;graphic.raycastTarget=false;
            var badge=style.Label(button.transform,"",2,28,32,14,10,SetupMenuDefinition.Shared.AccentInk,FontStyle.Bold,TextAnchor.MiddleCenter);
            var chip=style.Fill(DrivingMenuStyle.Rect(button.transform,"Binding badge",2,28,32,14),SetupMenuDefinition.Shared.Accent);
            chip.transform.SetSiblingIndex(badge.transform.GetSiblingIndex());
            refresh.Add(()=> {
                string text=Drive424InputBindings.Badge(assignments.Action(id,direction));bool bound=text.Length>0;
                badge.text=text;badge.gameObject.SetActive(bound);chip.gameObject.SetActive(bound);
                label.alignment=bound?TextAnchor.UpperCenter:TextAnchor.MiddleCenter;
                graphic.Assigning=assignments.Mode;graphic.Bound=bound;graphic.SetVerticesDirty();
            });
        }
        static string Axis(float value)=>Math.Abs(value)>=1000?(value/1000).ToString("0.#")+"k":value.ToString("0.##");
        void Graph(SetupMenuGraph d,float x,float y,float width) {
            if(!string.IsNullOrEmpty(d.context))style.Label(content,d.context,x,y,width,24,14,DrivingMenuStyle.Muted);
            style.Label(content,d.yLabel,x,y+24,width,24,16,DrivingMenuStyle.Muted);
            var rect=DrivingMenuStyle.Rect(content,d.kind,x+35,y+55,width-45,120);
            var plot=rect.gameObject.AddComponent<CarSetupPlot>();plot.Definition=d;plot.Model=model;plot.raycastTarget=false;plot.material=material;plots.Add(plot);
            var maximum=style.Label(content,"",x,y+45,34,24,13,DrivingMenuStyle.Muted);
            refresh.Add(()=>maximum.text=Axis(model.GraphYMax(d)));
            style.Label(content,Axis(d.yMin),x,y+158,34,24,13,DrivingMenuStyle.Muted);
            for(int i=0;i<=4;i++) {
                int tick=i;var label=style.Label(content,"",x+22+i*(width-45)/4,y+177,50,20,13,DrivingMenuStyle.Muted);
                refresh.Add(()=>label.text=Axis(Mathf.Lerp(d.xMin,model.GraphXMax(d),tick/4f)));
            }
            style.Label(content,d.xLabel,x+35,y+197,width-35,24,15,DrivingMenuStyle.Muted);
            for(int series=0;series<d.series.Length;series++) {
                if(d.kind!="driver-balance" && d.kind!="tyre-longitudinal" && d.kind!="tyre-lateral")continue;
                int index=series;var marker=style.Label(content,"",x+35,y+55,width-45,24,14,series==0?SetupMenuDefinition.Shared.Accent:SetupMenuDefinition.Shared.Comparison);
                refresh.Add(()=> {
                    float mx=-100,my=model.Sample(d,0,mx);
                    if(d.kind.StartsWith("tyre-")){var peak=d.series[index].points.OrderByDescending(p=>p.y).First();mx=peak.x;my=peak.y;}
                    marker.text=float.IsNaN(my)?"":my.ToString(d.kind=="driver-balance"?"F1":"F2")+(d.kind=="driver-balance"?"%":"");
                    if(float.IsNaN(my))return;
                    marker.rectTransform.anchoredPosition=new Vector2(x+40+(mx-d.xMin)/(d.xMax-d.xMin)*(width-45),
                        -(y+55+120*(1-(my-d.yMin)/(d.yMax-d.yMin))-25-index*16));
                });
            }
            for(int i=0;i<d.names.Length;i++)style.Label(content,d.names[i],x+i*width/2,y+220,width/2,24,14,i==0?SetupMenuDefinition.Shared.Accent:SetupMenuDefinition.Shared.Comparison);
        }
    }
}
