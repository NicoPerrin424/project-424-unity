using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Perrinn424;
using Perrinn424.UI;
using Object=UnityEngine.Object;
using NUnit.Framework;
using Perrinn.Drive424;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424SetupMenuTests
    {
        [Serializable] class Request {public string id;public Drive424UserSetupData carSetup;}
        static object Field(object target,string name)=>target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).GetValue(target);
        static void Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(target,args);
        [UnityTest] public IEnumerator MenuAppliesWhileMovingAndSavesOnlyAfterSuccessfulApplication()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            // Procedural motor synthesis requires an audio device; setup controls do not.
            if(Environment.GetCommandLineArgs().Contains("-noaudio"))
                foreach(var sound in Object.FindObjectsOfType<MGUAudioUpdater>(true))sound.enabled=false;
            yield return new EnterPlayMode();
            yield return ExerciseMenu();
            yield return new ExitPlayMode();
        }
        static IEnumerator ExerciseMenu()
        {
            yield return null;
            var car=Object.FindObjectOfType<Perrinn424CarController>();
            Assert.That(car,Is.Not.Null);
            string directory=Path.Combine(Path.GetTempPath(),"drive424-menu-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            int applying=0;Action<Perrinn424CarController> observe=c=>{Assert.That(c,Is.SameAs(car));applying++;};
            Drive424CarSetupModel.Applying+=observe;
            try {
                foreach(bool vr in new[]{false,true}) {
                    var canvas=new GameObject("Setup test canvas",typeof(RectTransform),typeof(Canvas));
                    Material material=vr?new Material(Resources.Load<Shader>("VRRecenterGuide")):null;
                    try {
                        var assembly=typeof(Drive424CarSetupModel).Assembly;
                        var style=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"),new object[]{material,1f});
                        var view=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.CarSetupView"),new object[]{style,canvas.transform,(UnityAction)(()=>{}),material});
                        var panel=(RectTransform)Field(view,"Root");panel.gameObject.SetActive(true);
                        var model=(Drive424CarSetupModel)Field(view,"model");Assert.That(model.Load(car),Is.True,model.Error);
                        Assert.That(Array.Exists(SetupMenuDefinition.Shared.colours,c=>c.id=="sand"),Is.False);
                        var label=car.GetComponent<Drive424DriverLabel>();
                        if(!label)label=car.gameObject.AddComponent<Drive424DriverLabel>();
                        label.Initialize(car.transform,new Drive424AppearanceData {displayName="Paint test driver",colourId="white"});
                        foreach(var colour in SetupMenuDefinition.Shared.colours) {
                            if(!new Drive424AppearanceData {colourId=colour.id}.DarkPaint)continue;
                            model.SetColour(colour.id);Assert.That(model.Apply(),Is.True,model.Error);
                            foreach(var hatchPanel in car.GetComponentsInChildren<Renderer>(true)) {
                                if(hatchPanel.name!="Roof Hatch White LOD0" && hatchPanel.name!="Roof Hatch White LOD1")continue;
                                var finish=new MaterialPropertyBlock();hatchPanel.GetPropertyBlock(finish,0);
                                Assert.That(finish.GetFloat("_Glossiness"),Is.EqualTo(.45f));
                                Assert.That(hatchPanel.sharedMaterial.GetFloat("_Glossiness"),Is.EqualTo(.75f));
                            }
                            foreach(var name in label.NameRenderers)Assert.That(name.GetComponent<TextMesh>().color,Is.EqualTo(Color.white));
                            int branding=0;
                            foreach(var renderer in car.GetComponentsInChildren<Renderer>(true)) {
                                for(int slot=0;slot<renderer.sharedMaterials.Length;slot++) {
                                    var artwork=renderer.sharedMaterials[slot];
                                    if(!artwork || !artwork.shader || artwork.shader.name!="PERRINN/CAD Branding")continue;
                                    var ink=new MaterialPropertyBlock();renderer.GetPropertyBlock(ink,slot);
                                    Assert.That(ink.GetColor("_InkColor"),Is.EqualTo(Color.white));branding++;
                                }
                            }
                            Assert.That(branding,Is.GreaterThan(0),"Production branding must receive white ink");
                        }
                        model.SetColour("white");Assert.That(model.Apply(),Is.True,model.Error);
                        foreach(var name in label.NameRenderers)Assert.That(name.GetComponent<TextMesh>().color,
                            Is.EqualTo(name.name=="Rear left"?Color.white:Color.black));
                        Call(view,"Build","driving");Call(view,"Tick");
                        foreach(var pair in new[]{new[]{"Braking slip target","Acceleration slip target"},new[]{"Braking slip authority","Acceleration slip authority"}}) {
                            var buttons=panel.GetComponentsInChildren<Button>();
                            var left=(RectTransform)buttons.Single(b=>b.name=="Increase "+pair[0]).transform;
                            var right=(RectTransform)buttons.Single(b=>b.name=="Increase "+pair[1]).transform;
                            Assert.That(left.anchoredPosition.y,Is.EqualTo(right.anchoredPosition.y),"Slip rows align across braking and acceleration");
                        }
                        var save=(Button)Field(view,"save");var status=(Text)Field(view,"status");
                        Assert.That(panel.GetComponentsInChildren<Button>().Any(b=>b.name=="Apply"),Is.False);
                        Assert.That(save.GetComponentInChildren<Text>().text,Is.EqualTo("Save unavailable"));
                        Assert.That(save.interactable,Is.False,"Live adjustments stay available without a browser save connection");
                        var plus=panel.GetComponentsInChildren<Button>().Single(b=>b.name=="Increase Hydraulic brake balance");
                        var minus=panel.GetComponentsInChildren<Button>().Single(b=>b.name=="Decrease Hydraulic brake balance");
                        var body=car.GetComponent<Rigidbody>();body.velocity=Vector3.forward*30;
                        model.Values["brake"]=50;Assert.That(model.Apply(),Is.True);
                        int before=applying;
                        UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(plus.gameObject);
                        plus.onClick.Invoke();AssertApplied(car,51);
                        Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject,Is.SameAs(plus.gameObject));Assert.That(applying,Is.EqualTo(before+1));
                        Assert.That(body.velocity.magnitude,Is.GreaterThan(20));
                        minus.onClick.Invoke();AssertApplied(car,50);
                        var held=(CarSetupStepButton)plus;float heldAt=Time.unscaledTime;
                        var viewport=(RectTransform)Field(view,"viewport");
                        var heldBounds=RectTransformUtility.CalculateRelativeRectTransformBounds(viewport,held.transform);
                        Call(view,"Move",-heldBounds.center.y-viewport.rect.height*.5f);Call(view,"Clip");
                        Assert.That(held.BeginHold(heldAt),Is.True);AssertApplied(car,51);
                        held.AdvanceHold(heldAt+.41f);AssertApplied(car,52);held.StopHold();
                        // Another input can update the running car while the menu is open.
                        var shortcut=new Drive424CarSetupModel();Assert.That(shortcut.Load(car),Is.True);
                        shortcut.Values["brake"]=55;Assert.That(shortcut.Apply(),Is.True);
                        plus.onClick.Invoke();AssertApplied(car,56);
                        shortcut.Load(car);shortcut.Values["brake"]=100;shortcut.Apply();
                        plus.onClick.Invoke();AssertApplied(car,100);Assert.That(plus.interactable,Is.False);
                        before=applying;plus.onClick.Invoke();Assert.That(applying,Is.EqualTo(before),"At the limit, no timed-lap invalidation");
                        shortcut.Load(car);shortcut.Values["brake"]=0;shortcut.Apply();
                        minus.onClick.Invoke();AssertApplied(car,0);Assert.That(minus.interactable,Is.False);
                        ((Button)Field(view,"revert")).onClick.Invoke();
                        AssertApplied(car,model.Default(SetupMenuDefinition.Shared.parameters.Single(p=>p.id=="brake")));
                        Call(view,"Build","audio");model.Values["simulationVolume"]=100;Assert.That(model.Apply(),Is.True);before=applying;
                        panel.GetComponentsInChildren<Button>().Single(b=>b.name=="Decrease Simulation volume").onClick.Invoke();
                        Assert.That(model.Values["simulationVolume"],Is.EqualTo(95));Assert.That(model.Error,Is.Null);
                        if(!Environment.GetCommandLineArgs().Contains("-noaudio"))Assert.That(AudioListener.volume,Is.EqualTo(.95f).Within(.0001f));
                        Assert.That(applying,Is.EqualTo(before),"Audio-only menu changes preserve timed laps");
                        Call(view,"Build","overview");
                        var chosen=SetupMenuDefinition.Shared.colours.First(c=>c.id!="white");
                        panel.GetComponentsInChildren<Button>().Single(b=>b.name==chosen.name).onClick.Invoke();
                        var reader=new Drive424SetupReader(car);Assert.That(reader.Capture(),Is.True);Assert.That(reader.ColourId,Is.EqualTo(chosen.id));
                        ((Button)Field(view,"revert")).onClick.Invoke();
                        Call(view,"Build","driving");
                        plus=panel.GetComponentsInChildren<Button>().Single(b=>b.name=="Increase Hydraulic brake balance");
                        Assert.That(File.Exists(Path.Combine(directory,"request.json")),Is.False,"Menu adjustments must never save automatically");
                        long started=(long)(Perrinn.Drive424.Drive424PairClient.Now*1000);
                string json="{\"version\":1,\"accountUid\":\"driver\",\"sessionId\":\""+new string('a',32)+"\",\"startedMonotonicMs\":"+started+",\"expiresMonotonicMs\":"+(started+28800000)+"}";
                        string context=Path.Combine(directory,"context.json");File.WriteAllText(context,json);
                        Drive424SetupMailbox.Attach(car.gameObject,context,Drive424Competition.Hash(json),"driver");
                        var mailbox=car.GetComponent<Drive424SetupMailbox>();
                        model.Values["brake"]=52;Call(view,"Tick");Assert.That(save.interactable,Is.True);
                        save.onClick.Invoke();AssertApplied(car,52);Assert.That(mailbox.Pending,Is.True);
                        var request=JsonUtility.FromJson<Request>(File.ReadAllText(Path.Combine(directory,"request.json")));
                        Assert.That(request.carSetup.brake,Is.EqualTo(52));Assert.That(save.GetComponentInChildren<Text>().text,Is.EqualTo("Saving…"));Assert.That(status.text,Is.Empty);
                        Assert.That(plus.interactable,Is.False);
                        before=applying;save.onClick.Invoke();plus.onClick.Invoke();Assert.That(applying,Is.EqualTo(before),"Pending saves block duplicate application and save");
                        Assert.That(model.Values["brake"],Is.EqualTo(52));
                        var saveRect=(RectTransform)save.transform;var saveBounds=saveRect.rect;
                        typeof(Drive424SetupMailbox).GetField("requestedAt",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(mailbox,Time.unscaledTime-11);
                        Call(mailbox,"Update");Call(view,"Tick");
                        Assert.That(save.GetComponentInChildren<Text>().text,Is.EqualTo("Waiting…"));Assert.That(saveRect.rect,Is.EqualTo(saveBounds));
                        Complete(mailbox,directory,request.id,"failed");Call(view,"Tick");
                        AssertApplied(car,52);Assert.That(save.GetComponentInChildren<Text>().text,Is.EqualTo("Save failed"));Assert.That(status.text,Is.Empty);
                        Assert.That(saveRect.rect,Is.EqualTo(saveBounds));Assert.That(plus.interactable,Is.True);
                        model.Values["brake"]=53;save.onClick.Invoke();AssertApplied(car,53);
                        request=JsonUtility.FromJson<Request>(File.ReadAllText(Path.Combine(directory,"request.json")));
                        Complete(mailbox,directory,request.id,"saved");Call(view,"Tick");Assert.That(save.GetComponentInChildren<Text>().text,Is.EqualTo("Saved"));
                        string previous=File.ReadAllText(Path.Combine(directory,"request.json"));before=applying;
                        car.enabled=false;plus.onClick.Invoke();
                        Assert.That(model.Values["brake"],Is.EqualTo(54).Within(.00001f),"Failed live application retains the edited value");
                        Assert.That(plus.name,Does.EndWith(" unavailable"));
                        Assert.That(File.ReadAllText(Path.Combine(directory,"request.json")),Is.EqualTo(previous));
                        save.onClick.Invoke();
                        Assert.That(File.ReadAllText(Path.Combine(directory,"request.json")),Is.EqualTo(previous),"Failed application must not request a save");
                        Assert.That(applying,Is.EqualTo(before));Assert.That(save.GetComponentInChildren<Text>().text,Is.EqualTo("Save failed"));Assert.That(status.text,Is.Empty);car.enabled=true;
                        Object.DestroyImmediate(mailbox);File.Delete(Path.Combine(directory,"request.json"));File.Delete(Path.Combine(directory,"result.json"));
                    } finally {Object.DestroyImmediate(canvas);if(material)Object.DestroyImmediate(material);}
                }
            } finally {Drive424CarSetupModel.Applying-=observe;Directory.Delete(directory,true);}
        }
        [Test] public void NumericPointerHoldStartsImmediatelyRepeatsAndStopsAtTheLimitWithoutAReleaseStep() {
            var host=new GameObject("Numeric hold",typeof(RectTransform),typeof(CarSetupStepButton));
            try {
                var button=host.GetComponent<CarSetupStepButton>();button.navigation=new Navigation{mode=Navigation.Mode.None};
                int steps=0;button.CanRepeat=()=>true;button.onClick.AddListener(()=>{steps++;if(steps==3)button.interactable=false;});
                var data=new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current){button=UnityEngine.EventSystems.PointerEventData.InputButton.Left};
                float now=Time.unscaledTime;button.OnPointerDown(data);Assert.That(steps,Is.EqualTo(1));
                button.AdvanceHold(now+.39f);Assert.That(steps,Is.EqualTo(1));
                button.AdvanceHold(now+.41f);Assert.That(steps,Is.EqualTo(2));
                button.AdvanceHold(now+.52f);Assert.That(steps,Is.EqualTo(3));
                button.AdvanceHold(now+1);button.OnPointerUp(data);button.OnPointerClick(data);Assert.That(steps,Is.EqualTo(3));
            } finally {Object.DestroyImmediate(host);}
        }
        [Test] public void HoldCancelsOnExitFocusModeAndLifetimeAndNeverCatchesUp() {
            var host=new GameObject("Hold cancellation",typeof(RectTransform),typeof(CarSetupStepButton));
            try {
                var button=host.GetComponent<CarSetupStepButton>();button.navigation=new Navigation{mode=Navigation.Mode.None};
                bool assigning=false;int steps=0;button.CanRepeat=()=>!assigning;button.onClick.AddListener(()=>steps++);
                Assert.That(button.BeginHold(0),Is.True);button.AdvanceHold(20);Assert.That(steps,Is.EqualTo(2),"One step after a stall, no catch-up loop");
                button.AdvanceHold(61);Assert.That(steps,Is.EqualTo(2),"A stuck hold ends within one minute");
                button.BeginHold(100);button.OnPointerExit(new UnityEngine.EventSystems.PointerEventData(null));button.AdvanceHold(101);Assert.That(steps,Is.EqualTo(3));
                button.BeginHold(200);Call(button,"OnApplicationFocus",false);button.AdvanceHold(201);Assert.That(steps,Is.EqualTo(4));
                button.BeginHold(300);assigning=true;button.AdvanceHold(301);Assert.That(steps,Is.EqualTo(5));
                var data=new UnityEngine.EventSystems.PointerEventData(null){button=UnityEngine.EventSystems.PointerEventData.InputButton.Left};
                button.OnPointerDown(data);Assert.That(steps,Is.EqualTo(5),"Assignment mode waits for an ordinary click");
                button.OnPointerUp(data);button.OnPointerClick(data);Assert.That(steps,Is.EqualTo(6));
            } finally {Object.DestroyImmediate(host);}
        }
        [Test] public void VrNumericHoldDoesNotDuplicateOnReleaseAndCancelsOnPointerLoss() {
            var host=new GameObject("VR numeric hold",typeof(RectTransform),typeof(CarSetupStepButton));
            try {
                var button=host.GetComponent<CarSetupStepButton>();int steps=0;button.CanRepeat=()=>true;button.onClick.AddListener(()=>steps++);
                var pointer=new VehiclePhysics.UI.VRSettingsPointer();float now=Time.unscaledTime;
                pointer.Step(button,true,false);Assert.That(steps,Is.EqualTo(1));button.AdvanceHold(now+.41f);Assert.That(steps,Is.EqualTo(2));
                pointer.Step(button,false,true);Assert.That(steps,Is.EqualTo(2));
                pointer.Step(button,true,false);pointer.Reset();button.AdvanceHold(now+2);Assert.That(steps,Is.EqualTo(3));
                pointer.Step(button,true,false);pointer.Step(null,false,false);pointer.Step(button,false,false);button.AdvanceHold(now+2);Assert.That(steps,Is.EqualTo(4));
                pointer.Step(button,false,true);Assert.That(steps,Is.EqualTo(4));
            } finally {Object.DestroyImmediate(host);}
        }

        static void Complete(Drive424SetupMailbox mailbox,string directory,string id,string state) {
            File.WriteAllText(Path.Combine(directory,"result.json"),"{\"id\":\""+id+"\",\"state\":\""+state+"\"}");
            typeof(Drive424SetupMailbox).GetField("nextRead",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(mailbox,0f);Call(mailbox,"Update");
        }
        static void AssertApplied(Perrinn424CarController car,float brake) {
            var actual=new Perrinn424RuntimeSetup.Setup();Assert.That(Perrinn424RuntimeSetup.CaptureSetup(car,actual),Is.True);
            Assert.That(actual.hydraulicBrakeBalance,Is.EqualTo(brake/100).Within(.00001));
        }
        [UnityTest] public IEnumerator ActivePageStaysHighlightedAcrossNavigationAndHover()
        {
            yield return new EnterPlayMode();
            foreach(bool vr in new[]{false,true}) {
                var canvas=new GameObject("Setup navigation test",typeof(RectTransform),typeof(Canvas));
                Material material=vr?new Material(Resources.Load<Shader>("VRRecenterGuide")):null;
                try {
                    var assembly=typeof(Drive424CarSetupModel).Assembly;
                    var style=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"),new object[]{material,1f});
                    var view=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.CarSetupView"),new object[]{style,canvas.transform,(UnityAction)(()=>{}),material});
                    var panel=(RectTransform)Field(view,"Root");panel.gameObject.SetActive(true);
                    var model=(Drive424CarSetupModel)Field(view,"model");
                    foreach(var p in SetupMenuDefinition.Shared.parameters)model.Values[p.id]=p.value;
                    foreach(var area in SetupMenuDefinition.Shared.areas) {
                        var button=panel.GetComponentsInChildren<Button>().Single(b=>b.GetComponentInChildren<Text>().text==area.name);
                        button.onClick.Invoke();
                        var other=panel.GetComponentsInChildren<Button>().Single(b=>b.GetComponentInChildren<Text>().text==(area.id=="motors"?"Tyres":"Motors"));
                        Call(view,"RefreshPresentation",other);
                        Assert.That(button.colors.normalColor,Is.EqualTo(SetupMenuDefinition.Shared.Accent));
                        Assert.That(button.GetComponentInChildren<Text>().color,Is.EqualTo(SetupMenuDefinition.Shared.AccentInk));
                        Assert.That(other.colors.normalColor,Is.EqualTo((Color)new Color32(39,53,62,255)));
                        if(vr)Assert.That(button.targetGraphic.color,Is.EqualTo(SetupMenuDefinition.Shared.Accent));
                        if(area.id=="motors") {
                            Assert.That(panel.GetComponentsInChildren<Text>().Any(t=>t.text.Contains("μ coefficient")),Is.False);
                            Assert.That(panel.GetComponentsInChildren<Text>().Any(t=>t.text=="rotor inertia"),Is.True);
                        }
                    }
                } finally {Object.DestroyImmediate(canvas);if(material)Object.DestroyImmediate(material);}
            }
            Assert.That(Drive424SetupCatalogue.All.Any(p=>p.Id=="muFront"),Is.True,"Preserve the physics/recording catalogue");
            Assert.That(Drive424SetupCatalogue.All.Any(p=>p.Id=="muRear"),Is.True);
            yield return new ExitPlayMode();
        }
        [Test] public void GeneratedGraphsMatchWebSamplesAndRetainUndefinedGaps()
        {
            var model=new Drive424CarSetupModel();
            foreach(var p in SetupMenuDefinition.Shared.parameters)model.Values[p.id]=p.value;
            Assert.That(SetupMenuDefinition.Shared.areas.Length,Is.EqualTo(9));
            foreach(var graph in SetupMenuDefinition.Shared.graphs)
                for(int series=0;series<graph.series.Length;series++)foreach(var point in graph.series[series].points) {
                    float actual=model.Sample(graph,series,point.x);
                    if(!point.valid){Assert.That(float.IsNaN(actual),Is.True,graph.kind);continue;}
                    Assert.That(actual,Is.EqualTo(point.y).Within(Math.Max(.001,Math.Abs(point.y)*.00001)),graph.kind+" at "+point.x);
                }
        }
        [Test] public void GeneratedControlsMatchTheLiveReaderAndRespectBounds()
        {
            var model=new Drive424CarSetupModel();int editable=0;
            foreach(var p in SetupMenuDefinition.Shared.parameters) {
                model.Values[p.id]=p.value;
                int index=Array.FindIndex(Drive424SetupCatalogue.All,d=>d.Id==p.id);
                Assert.That(index,Is.GreaterThanOrEqualTo(0),p.id);
                Assert.That(Drive424SetupCatalogue.All[index].Default,Is.EqualTo(p.value));
                Assert.That(Drive424SetupCatalogue.All[index].Permitted,Is.EqualTo(p.live));
                for(int n=0;n<128;n++)model.Step(p,1);
                Assert.That(model.Values[p.id],p.live?Is.LessThanOrEqualTo(p.max):Is.EqualTo(p.value));
                if(p.live)editable++;
            }
            Assert.That(editable,Is.EqualTo(27));
            Assert.That(model.Values["pushrodFront"],Is.EqualTo(55));
            Assert.That(model.Values["pushrodRear"],Is.EqualTo(70));
        }
        [Test] public void VrViewportEdgeControlsStayVisibleAndPickableAcrossWorldPoses()
        {
            var canvas=new GameObject("Moving VR setup",typeof(RectTransform),typeof(Canvas));
            var material=new Material(Resources.Load<Shader>("VRRecenterGuide"));
            canvas.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
            try {
                canvas.transform.localScale=Vector3.one*.0013f;
                var assembly=typeof(Drive424CarSetupModel).Assembly;
                var style=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"),new object[]{material,1f});
                var view=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.CarSetupView"),new object[]{style,canvas.transform,(UnityAction)(()=>{}),material});
                var panel=(RectTransform)Field(view,"Root");panel.gameObject.SetActive(true);
                var model=(Drive424CarSetupModel)Field(view,"model");
                foreach(var p in SetupMenuDefinition.Shared.parameters)model.Values[p.id]=p.value;
                for(int i=0;i<64;i++) {
                    canvas.transform.SetPositionAndRotation(new Vector3(3112.75f+i*.017f,68.2f,-5278.125f),Quaternion.Euler(i*.7f,i*5.3f,i*.13f));
                    Call(view,"Build","overview");Canvas.ForceUpdateCanvases();
                    var plus=((RectTransform)Field(view,"content")).GetComponentsInChildren<Button>().Single(b=>b.name=="+");
                    var buttons=(Button[])view.GetType().GetProperty("Buttons").GetValue(view);
                    if(i==8)CaptureViewport(panel);
                    Assert.That(buttons,Does.Contain(plus),"Top-edge colour assignment must be pickable at world pose "+i);
                    Assert.That(plus.GetComponentsInChildren<Graphic>().Where(g=>g.gameObject.activeInHierarchy).All(g=>g.enabled),Is.True,
                        "Top-edge assignment graphics must stay visible at world pose "+i);
                    var rect=(RectTransform)plus.transform;Vector3 point=rect.TransformPoint(rect.rect.center);
                    var ray=new Ray(point-panel.forward, panel.forward);
                    Assert.That(VehiclePhysics.UI.VRSettingsPointer.Pick(panel,buttons,ray,out _),Is.EqualTo(plus));
                }
                var content=(RectTransform)Field(view,"content");
                content.anchoredPosition=new Vector2(0,44.1f);Call(view,"Clip");
                var outside=content.GetComponentsInChildren<Button>().Single(b=>b.name=="+");
                Assert.That((Button[])view.GetType().GetProperty("Buttons").GetValue(view),Has.No.Member(outside),"Off-page controls must remain excluded.");
            } finally {Object.DestroyImmediate(canvas);Object.DestroyImmediate(material);}
        }

        static void CaptureViewport(RectTransform panel)
        {
            string output=Environment.GetEnvironmentVariable("DRIVE424_SETUP_VIEWPORT_PROOF");
            if(string.IsNullOrEmpty(output))return;
            Directory.CreateDirectory(output);
            var owner=new GameObject("VR viewport capture",typeof(Camera));var camera=owner.GetComponent<Camera>();
            foreach(var t in panel.GetComponentInParent<Canvas>().GetComponentsInChildren<Transform>(true))t.gameObject.layer=31;
            camera.cullingMask=1<<31;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color32(14,20,25,255);
            camera.nearClipPlane=.01f;camera.orthographic=true;camera.transform.SetPositionAndRotation(panel.TransformPoint(new Vector3(410,-400,-1000)),panel.rotation);
            try {
                foreach(int width in new[]{1600,390}) {
                    int height=width==1600?1000:844;camera.aspect=(float)width/height;
                    camera.orthographicSize=Mathf.Max(800*panel.lossyScale.y,820*panel.lossyScale.x/camera.aspect)*.55f;
                    var texture=new RenderTexture(width,height,24);var pixels=new Texture2D(width,height,TextureFormat.RGB24,false);var active=RenderTexture.active;
                    try {
                        texture.Create();camera.targetTexture=texture;Canvas.ForceUpdateCanvases();camera.Render();RenderTexture.active=texture;
                        pixels.ReadPixels(new Rect(0,0,width,height),0,0);pixels.Apply();File.WriteAllBytes(Path.Combine(output,"viewport-"+width+".png"),pixels.EncodeToPNG());
                    } finally {camera.targetTexture=null;RenderTexture.active=active;Object.DestroyImmediate(texture);Object.DestroyImmediate(pixels);}
                }
            } finally {Object.DestroyImmediate(owner);}
        }

        [Test] public void SharedSetupLayoutAndOptionalRenders()
        {
            foreach(bool vr in new[]{false,true}) {
                var canvas=new GameObject("Setup layout",typeof(RectTransform),typeof(Canvas));
                var cameraObject=new GameObject("Setup capture",typeof(Camera));
                Material material=vr?new Material(Resources.Load<Shader>("VRRecenterGuide")):null;
                try {
                    var assembly=typeof(Drive424CarSetupModel).Assembly;
                    var style=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"),new object[]{material,1f});
                    var view=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.CarSetupView"),new object[]{style,canvas.transform,(UnityAction)(()=>{}),material});
                    var panel=(RectTransform)Field(view,"Root");panel.gameObject.SetActive(true);
                    var model=(Drive424CarSetupModel)Field(view,"model");
                    foreach(var p in SetupMenuDefinition.Shared.parameters)model.Values[p.id]=p.value;
                    if(model.Values.ContainsKey("simulationVolume"))model.Values["simulationVolume"]=50;
                    var saveRect=(RectTransform)((Button)Field(view,"save")).transform;
                    var revertRect=(RectTransform)((Button)Field(view,"revert")).transform;
                    var assignRect=(RectTransform)((Button)Field(view,"assign")).transform;
                    Assert.That(revertRect.sizeDelta,Is.EqualTo(saveRect.sizeDelta));
                    Assert.That(assignRect.sizeDelta,Is.EqualTo(saveRect.sizeDelta));
                    Assert.That(revertRect.anchoredPosition.y,Is.EqualTo(saveRect.anchoredPosition.y));
                    Assert.That(assignRect.anchoredPosition.y,Is.EqualTo(saveRect.anchoredPosition.y));
                    float firstGap=revertRect.anchoredPosition.x-saveRect.anchoredPosition.x-saveRect.rect.width;
                    float secondGap=assignRect.anchoredPosition.x-revertRect.anchoredPosition.x-revertRect.rect.width;
                    Assert.That(firstGap,Is.GreaterThanOrEqualTo(8));Assert.That(secondGap,Is.EqualTo(firstGap));
                    foreach(var area in SetupMenuDefinition.Shared.areas) {
                        var tab=panel.GetComponentsInChildren<Button>().Single(b=>b.GetComponentInChildren<Text>().text==area.name);
                        var rect=(RectTransform)tab.transform;
                        Assert.That(rect.anchoredPosition.y-rect.sizeDelta.y,Is.GreaterThanOrEqualTo(saveRect.anchoredPosition.y+8),"Tabs must clear action hit areas");
                    }
                    string output=Environment.GetEnvironmentVariable("DRIVE424_SETUP_PROOF");
                    if(string.IsNullOrEmpty(output))continue;
                    Directory.CreateDirectory(output);
                    var camera=cameraObject.GetComponent<Camera>();camera.clearFlags=CameraClearFlags.SolidColor;
                    camera.backgroundColor=new Color32(14,20,25,255);camera.cullingMask=1<<31;camera.nearClipPlane=.01f;
                    var surface=canvas.GetComponent<Canvas>();surface.renderMode=RenderMode.ScreenSpaceCamera;surface.worldCamera=camera;surface.planeDistance=1;
                    panel.anchorMin=panel.anchorMax=panel.pivot=new Vector2(.5f,.5f);panel.anchoredPosition=Vector2.zero;
                    foreach(int width in new[]{1600,390}) {
                        int height=width==1600?1000:844;
                        panel.localScale=Vector3.one*Mathf.Min((width-24)/820f,(height-24)/800f);
                        var texture=new RenderTexture(width,height,24);var pixels=new Texture2D(width,height,TextureFormat.RGB24,false);
                        var previous=RenderTexture.active;
                        try {
                            camera.targetTexture=texture;
                            foreach(string area in new[]{"overview","suspension","audio"}) {
                                if(!SetupMenuDefinition.Shared.areas.Any(a=>a.id==area))continue;
                                Call(view,"Build",area);Call(view,"RefreshPresentation",new object[]{null});
                                foreach(var t in canvas.GetComponentsInChildren<Transform>(true))t.gameObject.layer=31;
                                Canvas.ForceUpdateCanvases();camera.Render();RenderTexture.active=texture;
                                pixels.ReadPixels(new Rect(0,0,width,height),0,0);pixels.Apply();
                                File.WriteAllBytes(Path.Combine(output,"setup-"+(vr?"vr":"desktop")+"-"+area+"-"+width+".png"),pixels.EncodeToPNG());
                            }
                        } finally {camera.targetTexture=null;RenderTexture.active=previous;Object.DestroyImmediate(pixels);texture.Release();Object.DestroyImmediate(texture);}
                    }
                } finally {Object.DestroyImmediate(canvas);Object.DestroyImmediate(cameraObject);if(material)Object.DestroyImmediate(material);}
            }
        }
    }
}
