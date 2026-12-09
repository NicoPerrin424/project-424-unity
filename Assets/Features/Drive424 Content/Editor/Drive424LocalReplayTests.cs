using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Cinemachine;
using EdyCommonTools;
using Perrinn424.CameraSystem;
using VehiclePhysics;

public sealed class Drive424LocalReplayTests
{
    [Test] public void MinimumTimelineZoomPreservesTheSelectedCentreWithoutRepeatedDrift()
    {
        var root=new GameObject("Replay zoom fixture",typeof(RectTransform),typeof(Canvas));
        var viewType=typeof(Perrinn424.UI.UserInterfaceController).Assembly.GetType("Perrinn424.UI.Drive424ReplayView",true);
        int seeks=0;
        var view=(IDisposable)Activator.CreateInstance(viewType,new object[]{root.transform,(Action)(()=>{}),
            (Action<long>)(_=>seeks++),(Action<long>)(_=>{}),(Action)(()=>{})});
        try {
            viewType.GetMethod("SetHour").Invoke(view,new object[]{0L,new Drive424RecordingIndex{parts=Array.Empty<Drive424RecordingPart>()}});
            var slider=root.GetComponentInChildren<UnityEngine.UI.Slider>();
            var timeline=Array.Find(slider.GetComponents<MonoBehaviour>(),item=>item.GetType().Name=="Drive424ReplayTimeline");
            var type=timeline.GetType();
            var range=(Action<float,float,bool>)slider.GetType().GetProperty("ZoomRange").GetValue(slider);
            for(int zoom=0;zoom<12;zoom++) {
                float extent=slider.maxValue;
                range(extent*.375f,extent*.625f,true);
                long start=(long)type.GetProperty("Start").GetValue(timeline);
                Assert.That(start+(slider.maxValue+1)/2d,Is.EqualTo(43200000).Within(1000),
                    "The selected centre stays fixed when the minimum expands a narrow drag range");
            }
            Assert.That(slider.maxValue,Is.EqualTo(299999));
            Assert.That(seeks,Is.Zero,"Zooming never seeks or starts a download");
            type.GetMethod("SetWindow").Invoke(timeline,new object[]{0L,60000L});
            Assert.That(type.GetProperty("Start").GetValue(timeline),Is.EqualTo(0L));
            type.GetMethod("SetWindow").Invoke(timeline,new object[]{86340000L,60000L});
            Assert.That(type.GetProperty("Start").GetValue(timeline),Is.EqualTo(86100000L),"Day boundaries remain enforced");
        } finally {Object.DestroyImmediate(root);}
    }
    static Drive424PairProtocol.State Motion(uint sequence = 1) => new Drive424PairProtocol.State {
        timed = true, sequence = sequence, sourceTime = 100 + sequence * .05, simulationRate = 1,
        rotation = Quaternion.identity, position = new Vector3(sequence * .5f, 1, 0), velocity = Vector3.right * 10,
        steer = 500, throttle = 7000, gear = 2, replayBot = true
    };
    static Drive424LocalReplayData Clip() => new Drive424LocalReplayData {
        scenePath = "Assets/Scenes/424 Silverstone Scene.unity", duration = 1,
        samples = new[] {
            new Drive424LocalReplayData.Sample { time = 0, car = 0, state = Motion() },
            new Drive424LocalReplayData.Sample { time = .05, car = 0, state = Motion(2) }
        }
    };
    [Test] public void LocalFileRoundTripsMotionWithoutTransportCredentialsAndNeverOverwrites()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try {
            Clip().Save(path); var loaded = Drive424LocalReplayData.Load(path);
            Assert.That(loaded.samples.Length, Is.EqualTo(2));
            Assert.That(loaded.samples[1].state.position, Is.EqualTo(Motion(2).position));
            Assert.That(loaded.samples[1].state.throttle, Is.EqualTo(7000));
            Assert.That(loaded.samples[1].time, Is.EqualTo(.05));
            Assert.That(loaded.samples[1].state.ackSequence, Is.Zero);
            Assert.Throws<IOException>(() => Clip().Save(path));
        } finally { File.Delete(path); }
    }
    [Test] public void RejectsInvalidTimelinesMotionAndWorkBounds()
    {
        var data = Clip(); data.duration = 61; Assert.Throws<InvalidDataException>(data.Validate);
        data = Clip(); data.samples[0].time = -.1; Assert.Throws<InvalidDataException>(data.Validate);
        data = Clip(); data.samples[1].time = -.1; Assert.Throws<InvalidDataException>(data.Validate);
        data = Clip(); data.samples[1].state.velocity.x = float.NaN; Assert.Throws<InvalidDataException>(data.Validate);
        data = Clip(); data.samples[1].state.sequence = 1; Assert.Throws<InvalidDataException>(data.Validate);
        data = Clip(); data.samples[1].state.ackSequence = 20; Assert.Throws<InvalidDataException>(data.Validate);
        data = Clip(); data.samples = new Drive424LocalReplayData.Sample[2601]; Assert.Throws<InvalidDataException>(data.Validate);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try {
            using (var stream = File.Create(path)) stream.SetLength(Drive424LocalReplayData.MaximumBytes + 1);
            Assert.Throws<InvalidDataException>(() => Drive424LocalReplayData.Load(path));
        } finally { File.Delete(path); }
    }
    [Test] public void ReplayUsesProductionPredictionWithoutLiveClockHandshakeAndPreservesExpiry()
    {
        using var peer = Drive424PairClient.CreateEditorReplay();
        double now = Drive424PairClient.Now;
        Assert.That(peer.AcceptEditorReplay(Motion(), now, .02), Is.True);
        Assert.That(peer.Clock.Ready, Is.False, "Replay must not manufacture a live network handshake");
        Assert.That(peer.AcceptEditorReplay(Motion(2), now, .04), Is.True);
        Assert.That(Drive424PairTargetPrediction.TryPredict(peer, Drive424PairClockMode.PhysicsStepTime, now,
            Time.timeAsDouble, out var target, out float age, out _, out _, out var failure), Is.True, failure.ToString());
        Assert.That(age, Is.EqualTo(.04).Within(.001), "Receipt age belongs to render time rather than the preceding physics tick.");
        Assert.That(target.position.x, Is.GreaterThan(Motion(2).position.x));
        Assert.That(peer.Latest.replayBot, Is.True);
        Assert.That(peer.AcceptEditorReplay(Motion(3), now, .251), Is.False);
        Assert.That(peer.AcceptEditorReplay(Motion(3), now, double.NaN), Is.False);
        Assert.That(peer.AcceptEditorReplay(Motion(2), now, .01), Is.False);
        Assert.That(Drive424PairTargetPrediction.TryPredict(peer, Drive424PairClockMode.PhysicsStepTime, now + .3,
            Time.fixedTimeAsDouble + .3, out _, out _, out _, out _, out _), Is.False);
    }
    [UnityTest, Timeout(30000)]
    public IEnumerator SavedTwoCarRecordingRunsRealClonePhysicsWithoutANetworkConnection()
    {
        const string scenePath = "Assets/LocalReplayPhysicsFixture-test-only.unity";
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(scene, scenePath);
        yield return new EnterPlayMode();
        var staging = new GameObject("Inactive replay template"); staging.SetActive(false);
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.transform.position = new Vector3(0, -.5f, 0); ground.transform.localScale = new Vector3(200, 1, 200);
        var rigObject = new GameObject("Replay output rig"); rigObject.SetActive(false);
        var controls = new GameObject("Replay camera controls"); controls.SetActive(false);
        Drive424LocalReplayPlayer player = null;
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var template = Object.Instantiate(prefab, staging.transform);
            foreach (var script in template.GetComponentsInChildren<MonoBehaviour>(true))
                if (script && !Drive424PairClone.Keeps(script.GetType())) script.enabled = false;
            foreach (var camera in template.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
            foreach (var listener in template.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
            var source = template.GetComponent<Perrinn424CarController>();
            var body = source.GetComponent<Rigidbody>(); body.position = new Vector3(-30, 1, -30);
            var config = template.GetComponentInChildren<VPCameraTarget>(true);
            var rig = rigObject.AddComponent<VPCameraController>(); rig.target = template.transform;
            rigObject.AddComponent<CinemachineBrain>();
            var output = new GameObject("Replay camera"); output.transform.SetParent(rigObject.transform);
            var outputCamera = output.AddComponent<Camera>(); output.AddComponent<CameraFovController>();
            var controller = controls.AddComponent<CameraController>();
            controller.mainCamera = outputCamera; controller.tvCameraSystem = rigObject.transform;
            template.transform.SetParent(null, true);
            rigObject.SetActive(true); controls.SetActive(true);
            yield return null;
            var samples = new List<Drive424LocalReplayData.Sample>();
            for (int step = 0; step < 20; step++) for (int car = 0; car < 2; car++) {
                var state = Motion((uint)step + 1); state.slot = car; state.steer = 0; state.throttle = 0;
                state.position = new Vector3(step * .5f, 1, car * 15);
                samples.Add(new Drive424LocalReplayData.Sample { time = step * .05, car = car, state = state });
            }
            new Drive424LocalReplayData { scenePath = scenePath, duration = 1, samples = samples.ToArray() }.Save(path);
            body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero;
            var originalTarget = rig.target;
            player = new Drive424LocalReplayPlayer(source, Drive424LocalReplayData.Load(path));
            Assert.That(rig.target, Is.Not.EqualTo(originalTarget));
            while (player.Elapsed < .9) { player.Step(); yield return null; }
            player.Step();
            var hulls = new Collider[2];
            for (int car = 0; car < 2; car++) {
                var clone = player.Car(car); Assert.That(clone, Is.Not.Null);
                Assert.That(clone.GetComponent<Perrinn424CarController>().wheelCount, Is.EqualTo(4));
                Assert.That(clone.GetComponent<Drive424PairInput>().PositionUpdates, Is.GreaterThan(20));
                Assert.That(clone.transform.position.x, Is.GreaterThan(5));
                Assert.That(clone.GetComponent<Drive424PairInput>().Collisions.PhysicalContactEnabled, Is.False);
                hulls[car] = clone.GetComponent<Perrinn424CollisionPenalty>().bodyCollider;
                Assert.That(Physics.GetIgnoreCollision(source.GetComponent<Perrinn424CollisionPenalty>().bodyCollider, hulls[car]), Is.True);
            }
            Assert.That(Physics.GetIgnoreCollision(hulls[0], hulls[1]), Is.True);
            player.Followed = 1; player.Step();
            player.Dispose(); player = null;
            Assert.That(rig.target, Is.EqualTo(originalTarget), "Stopping restores the original camera");
            var originalRenderers=template.GetComponentsInChildren<Renderer>(true);
            var originalVisible=Array.ConvertAll(originalRenderers,item=>item.enabled);
            var originalSuppressed=Array.ConvertAll(originalRenderers,item=>item.forceRenderingOff);
            var sourceProjectors=template.GetComponentsInChildren<Projector>(true);
            var originalProjectors=Array.ConvertAll(sourceProjectors,item=>item.enabled);
            Assert.That(sourceProjectors.Length,Is.GreaterThan(0),"Production car must exercise its independent shadow projector");
            float previousTime=Time.timeScale;
            try {
                Time.timeScale=0;
                using(var recorded=new Drive424ReplayActors(source,"recorded-driver")) {
                    for(int car=0;car<9;car++) {
                        var state=Motion();state.position=new Vector3(car*15,1,0);
                        var driver=new Drive424RecordedDriver {id=car==0?"own":"bot"+car,slot=car,accountUid=car==0?"recorded-driver":"",
                            name=car==0?"Recorded driver":"Recorded bot "+car,colourId="blue",bot=car>0};
                        recorded.Feed(new Drive424RecordingData.Frame {at=950,car=car,state=state},driver,1000);
                        state.sequence=2;state.sourceTime+=.05;state.position+=state.velocity*.05f;
                        recorded.Feed(new Drive424RecordingData.Frame {at=1000,car=car,state=state},driver,1000);
                    }
                    recorded.Rebase(1000);recorded.Tick(1000,true);
                    Assert.That(recorded.Count,Is.EqualTo(9));Assert.That(recorded.SelectedName,Is.EqualTo("Recorded driver"));
                    Assert.That(recorded.Names.Length,Is.EqualTo(9));
                    var entries=(System.Collections.IDictionary)typeof(Drive424TrafficDisplay).GetField("cars",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(source.GetComponent<Drive424TrafficDisplay>());
                    Assert.That(entries.Count,Is.EqualTo(8),"Every other recorded driver occupies a relative-position row");
                    var marker=(UnityEngine.UI.Text)typeof(Drive424TrafficDisplay).GetField("ownPositionText",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(source.GetComponent<Drive424TrafficDisplay>());
                    Assert.That(marker.text,Is.EqualTo("Recorded driver"));
                    var traffic=source.GetComponent<Drive424TrafficDisplay>();
                    var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                    typeof(Drive424TrafficDisplay).GetMethod("Update",flags).Invoke(traffic,null);
                    var ids=(string[])typeof(Drive424TrafficDisplay).GetField("rowIds",flags).GetValue(traffic);
                    var rows=(GameObject[])typeof(Drive424TrafficDisplay).GetField("rows",flags).GetValue(traffic);
                    rows[Array.IndexOf(ids,"recorded-8")].GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
                    recorded.Tick(1000,true);Assert.That(recorded.SelectedName,Is.EqualTo("Recorded bot 8"));
                    typeof(Drive424TrafficDisplay).GetField("nextRefresh",flags).SetValue(traffic,0f);
                    typeof(Drive424TrafficDisplay).GetMethod("Update",flags).Invoke(traffic,null);
                    rows[Array.IndexOf(ids,"recorded-0")].GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
                    recorded.Tick(1000,true);Assert.That(recorded.SelectedName,Is.EqualTo("Recorded driver"));
                    Assert.That(source.paused,Is.True);Assert.That(body.isKinematic,Is.True);
                    Assert.That(Array.TrueForAll(originalRenderers,item=>item.forceRenderingOff),Is.True);
                    Assert.That(Array.TrueForAll(sourceProjectors,item=>!item.enabled),Is.True);
                    Assert.That(Array.Exists(recorded.SelectedCar.GetComponentsInChildren<Renderer>(true),item=>item.enabled && !item.forceRenderingOff),Is.True,
                        "Replay clones must not inherit source suppression");
                    Assert.That(Array.ConvertAll(recorded.SelectedCar.GetComponentsInChildren<Projector>(true),item=>item.enabled),Is.EqualTo(originalProjectors));
                    var removedCar=recorded.SelectedCar;
                    Assert.That(recorded.SelectedCar.GetComponent<Drive424PairInput>().Collisions.PhysicalContactEnabled,Is.False);
                    Assert.That(recorded.SelectedCar.GetComponent<Perrinn424CarController>().paused,Is.False);
                    Assert.That(recorded.SelectedCar.GetComponentsInChildren<Perrinn424.Perrinn424Input>(true),Is.Empty);
                    recorded.SelectNext();recorded.Tick(1000,true);Assert.That(recorded.SelectedName,Is.EqualTo("Recorded bot 1"));Assert.That(marker.text,Is.EqualTo("Recorded bot 1"));
                    recorded.Reset();Assert.That(recorded.Count,Is.Zero);
                    Assert.That(removedCar==null,Is.True,"Seek/reset destroys the entire replay hierarchy including lamps and projectors");
                    Assert.That(Array.TrueForAll(sourceProjectors,item=>!item.enabled),Is.True,"Source remains hidden until replay closes");
                }
            } finally {Time.timeScale=previousTime;}
            using(var sticky=new Drive424ReplayActors(source,"owner-not-recorded")) {
                void AddCar(string id,int slot,string name) {
                    for(int sample=0;sample<2;sample++) {
                        var state=Motion((uint)sample+1);state.position=new Vector3(slot*15,1,0);
                        sticky.Feed(new Drive424RecordingData.Frame {at=9950+sample*50,state=state},
                            new Drive424RecordedDriver {id=id,slot=slot,name=name,bot=true,colourId="white"},10000);
                    }
                }
                AddCar("keep",0,"Kept car");AddCar("other",1,"Other car");sticky.Tick(10000,true);
                Assert.That(sticky.SelectedName,Is.EqualTo("Kept car"));
                sticky.Reset();AddCar("other",0,"Other car");AddCar("keep",7,"Kept car");sticky.Tick(10000,true);
                Assert.That(sticky.SelectedName,Is.EqualTo("Kept car"),"Seeking retains the default car despite changed feed order and seat");
                sticky.SelectNext();sticky.Tick(10000,true);Assert.That(sticky.SelectedName,Is.EqualTo("Other car"));
                sticky.Reset();AddCar("keep",2,"Kept car");AddCar("other",8,"Other car");sticky.Tick(10000,true);
                Assert.That(sticky.SelectedName,Is.EqualTo("Other car"),"An explicit selection also survives changed seat numbers");
                sticky.Reset();AddCar("keep",3,"Kept car");sticky.Tick(10000,true);
                Assert.That(sticky.SelectedName,Is.EqualTo("Kept car"),"A missing selected car allows a recorded fallback");
                sticky.Reset();AddCar("keep",3,"Kept car");AddCar("other",0,"Other car");sticky.Tick(10000,true);
                Assert.That(sticky.SelectedName,Is.EqualTo("Other car"),"Returning to a time containing the selected car restores it");
            }
            Assert.That(body.isKinematic,Is.False);Assert.That(source.paused,Is.False);
            Assert.That(Array.ConvertAll(originalRenderers,item=>item.enabled),Is.EqualTo(originalVisible));
            Assert.That(Array.ConvertAll(originalRenderers,item=>item.forceRenderingOff),Is.EqualTo(originalSuppressed));
            Assert.That(Array.ConvertAll(sourceProjectors,item=>item.enabled),Is.EqualTo(originalProjectors));
            Assert.That(rig.target,Is.EqualTo(originalTarget));
            // Exercise the shipped timeline through real UI raycasts, rather than invoking its seek callback.
            var uiRoot=new GameObject("Recorded timeline test",typeof(RectTransform),typeof(UnityEngine.Canvas),typeof(UnityEngine.UI.GraphicRaycaster));
            var events=new GameObject("Replay UI events",typeof(UnityEngine.EventSystems.EventSystem));
            IDisposable timeline=null;
            var runtimeObject=new GameObject("Replay pointer runtime regression");
            var runtime=runtimeObject.AddComponent<Drive424ReplayRuntime>();
            var runtimeFlags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            void RuntimeField(string name,object value)=>typeof(Drive424ReplayRuntime).GetField(name,runtimeFlags).SetValue(runtime,value);
            RuntimeField("source",source);RuntimeField("oldTime",Time.timeScale);RuntimeField("hour",0L);
            RuntimeField("access",new Drive424RecordingAccess { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),version=1,accountUid="test",trackId="silverstone",token="signed.permission",expiresAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+60000,
                indexUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex",chunkUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk"});
            RuntimeField("actors",new Drive424ReplayActors(source,"test"));Time.timeScale=0;
            var loadedIndex=new Drive424RecordingIndex {parts=new[]{new Drive424RecordingPart {id="cached",startedAt=0,endedAt=60000}}};
            RuntimeField("index",loadedIndex);
            var loadedHours=(Dictionary<long,Drive424RecordingIndex>)typeof(Drive424ReplayRuntime).GetField("hours",runtimeFlags).GetValue(runtime);
            loadedHours[61200000]=new Drive424RecordingIndex {parts=Array.Empty<Drive424RecordingPart>()};
            loadedHours[0]=loadedIndex;loadedHours[64800000]=new Drive424RecordingIndex {parts=Array.Empty<Drive424RecordingPart>()};
            string fixture=(string)typeof(Drive424RecordingTests).GetField("Fixture",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetRawConstantValue();
            var cached=Drive424RecordingData.Decode(Convert.FromBase64String(fixture),"silverstone");
            cached.Header.startedAt=0;cached.Header.endedAt=60000;
            for(int i=0;i<cached.Frames.Length;i++)cached.Frames[i].at=35000+i;
            ((Dictionary<string,Drive424RecordingData>)typeof(Drive424ReplayRuntime).GetField("cache",runtimeFlags).GetValue(runtime))["cached"]=cached;
            try {
                uiRoot.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                long sought=-1;bool driveSeek=false;int seekCount=0;
                var viewType=typeof(Perrinn424.UI.UserInterfaceController).Assembly.GetType("Perrinn424.UI.Drive424ReplayView",true);
                timeline=(IDisposable)Activator.CreateInstance(viewType,new object[] {uiRoot.transform,(Action)(()=>{}),
                    (Action<long>)(value=>{seekCount++;sought=value;if(driveSeek)typeof(Drive424ReplayRuntime).GetMethod("Seek",runtimeFlags).Invoke(runtime,new object[]{value});}),(Action<long>)(_=>{}),(Action)(()=>{})});
                RuntimeField("view",timeline);
                viewType.GetMethod("Tick").Invoke(timeline,new object[] {0L,false,"Recorded driver",2});
                var buttons=uiRoot.GetComponentsInChildren<UnityEngine.UI.Button>();
                var back=Array.Find(buttons,b=>b.GetComponentInChildren<UnityEngine.UI.Text>().text=="‹ 10s");
                var forward=Array.Find(buttons,b=>b.GetComponentInChildren<UnityEngine.UI.Text>().text=="10s ›");
                Assert.That(back,Is.Not.Null);Assert.That(forward,Is.Not.Null);
                back.onClick.Invoke();Assert.That(sought,Is.EqualTo(-10000));
                forward.onClick.Invoke();Assert.That(sought,Is.EqualTo(10000));
                Assert.That(uiRoot.GetComponentsInChildren<UnityEngine.UI.Dropdown>().Length,Is.EqualTo(1));
                Assert.That(uiRoot.GetComponentInChildren<UnityEngine.UI.Dropdown>().options.Count,Is.EqualTo(91),"A rolling ninety-day window includes the partial oldest UTC date");
                RuntimeField("pendingSeek",null);RuntimeField("lastSeek",-10d);driveSeek=true;
                viewType.GetMethod("SetHour").Invoke(timeline,new object[]{0L,new Drive424RecordingIndex {parts=new[]{new Drive424RecordingPart {raceStarts=new[]{64800000L}}}}});
                Canvas.ForceUpdateCanvases();
                yield return null; // Populate native CanvasRenderer depths before the pointer raycast.
                var slider=uiRoot.GetComponentInChildren<UnityEngine.UI.Slider>();
                var rect=(RectTransform)slider.transform;
                var track=(RectTransform)rect.Find("Track");
                float trackCentre=-track.anchoredPosition.y+track.rect.height*.5f;
                var pointer=new UnityEngine.EventSystems.PointerEventData(events.GetComponent<UnityEngine.EventSystems.EventSystem>()) {
                    button=UnityEngine.EventSystems.PointerEventData.InputButton.Left,
                    position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*.75f,-trackCentre)))
                };
                var hits=new List<UnityEngine.EventSystems.RaycastResult>();
                uiRoot.GetComponent<UnityEngine.UI.GraphicRaycaster>().Raycast(pointer,hits);
                Assert.That(hits,Is.Not.Empty,"The timeline needs a real clickable hit area");
                void Send(UnityEngine.EventSystems.ExecuteEvents.EventFunction<UnityEngine.EventSystems.IPointerDownHandler> handler) =>
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,handler);
                void Click(int previousCount,int count) {
                    pointer.clickCount=previousCount;
                    Send(UnityEngine.EventSystems.ExecuteEvents.pointerDownHandler);
                    // Match StandaloneInputModule: clickCount is assigned after pointerDown.
                    pointer.clickCount=count;
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerUpHandler);
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
                }
                // Bars, progress and labels share the same hover, seek and drag gestures.
                driveSeek=false;
                foreach(float y in new[]{5f,14f,trackCentre,rect.rect.height-4}) {
                    pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*.75f,-y)));
                    hits.Clear();uiRoot.GetComponent<UnityEngine.UI.GraphicRaycaster>().Raycast(pointer,hits);
                    Assert.That(hits,Is.Not.Empty);
                    Assert.That(UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerDownHandler>(hits[0].gameObject),Is.EqualTo(slider.gameObject),"The activity, progress and tick regions must all receive gestures");
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerEnterHandler);
                    var tooltip=Array.Find(uiRoot.GetComponentsInChildren<UnityEngine.UI.Text>(),t=>t.transform.parent.name=="Inspected time label");
                    Assert.That(tooltip.gameObject.activeInHierarchy,Is.True);Assert.That(tooltip.text,Is.EqualTo("Race start · 18:00:00"));
                    var preview=rect.Find("Seek preview");
                    Assert.That(preview.gameObject.activeSelf,Is.True,"The yellow seek preview covers bars, progress and labels");
                    Assert.That(((RectTransform)preview).anchoredPosition.x,Is.EqualTo(rect.rect.width*.75f).Within(.01));
                    Assert.That(preview.GetComponent<UnityEngine.UI.Graphic>().raycastTarget,Is.False,"The preview dot must not intercept gestures");
                    Assert.That(preview.GetComponent<UnityEngine.UI.Graphic>().color,Is.EqualTo((Color)new Color32(243,207,90,255)));
                    Assert.That(tooltip.fontStyle,Is.EqualTo(FontStyle.Bold));
                    Assert.That(tooltip.transform.parent.GetComponent<UnityEngine.UI.Graphic>().raycastTarget,Is.False);
                    int beforeClick=seekCount;Click(0,1);
                    Assert.That(seekCount,Is.EqualTo(beforeClick+1),"Every timeline height seeks on a single click");
                    pointer.scrollDelta=Vector2.up;
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.scrollHandler);
                    Assert.That(slider.maxValue,Is.EqualTo(86399999),"Scrolling never zooms at any timeline height");
                    Click(1,2);Assert.That(slider.maxValue,Is.EqualTo(86399999),"Double-click resets at every height");
                    pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*.5f,-y)));Send(UnityEngine.EventSystems.ExecuteEvents.pointerDownHandler);
                    pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*.25f,-y)));
                    int beforeRange=seekCount;
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.dragHandler);
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerUpHandler);
                    Assert.That(slider.maxValue,Is.InRange(21598999,21600999),"Drag zoom works at every height");
                    Assert.That(seekCount,Is.EqualTo(beforeRange));
                    Click(1,2);Assert.That(slider.maxValue,Is.EqualTo(86399999));
                }
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerExitHandler);
                Assert.That(rect.Find("Seek preview").gameObject.activeSelf,Is.False,"Leaving the timeline hides the seek preview");
                foreach(float fraction in new[]{0f,1f}) {
                    pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*fraction,-30)));
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(slider.gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerEnterHandler);
                    var label=(RectTransform)uiRoot.transform.Find("Replay timeline/Inspected time label");
                    Assert.That(label.anchoredPosition.x,Is.InRange(20,rect.rect.width+20-label.rect.width));
                }
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(slider.gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.cancelHandler);
                Assert.That(rect.Find("Seek preview").gameObject.activeSelf,Is.False,"Escape dismisses the preview without changing the selected time");
                Assert.That(uiRoot.transform.Find("Replay timeline/Inspected time label").gameObject.activeSelf,Is.False);
                Assert.That(((RectTransform)rect.Find("Track")).anchoredPosition,Is.EqualTo(((RectTransform)rect.Find("Progress")).anchoredPosition),"Elapsed and remaining time share one track");
                Assert.That(((RectTransform)rect.Find("Progress")).rect.height,Is.GreaterThanOrEqualTo(7),"The progress track remains visibly thicker");
                driveSeek=true;
                pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*.75f,-trackCentre)));
                pointer.useDragThreshold=false;
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.initializePotentialDrag);
                Assert.That(pointer.useDragThreshold,Is.True,"Small pointer motion must remain a click instead of starting a zoom gesture");
                Click(0,1);
                Assert.That(sought,Is.EqualTo(64800000).Within(8),"A click selects the exact progress position");
                yield return null;yield return null;
                Assert.That((double)typeof(Drive424ReplayRuntime).GetField("at",runtimeFlags).GetValue(runtime),Is.EqualTo(sought),"Selecting a known gap preserves the exact time");
                Assert.That(typeof(Drive424ReplayRuntime).GetField("request",runtimeFlags).GetValue(runtime),Is.Null,"A cached empty hour makes no download");
                long beforeZoom=sought;
                pointer.scrollDelta=Vector2.up;
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerEnterHandler);
                var inspected=Array.Find(uiRoot.GetComponentsInChildren<UnityEngine.UI.Text>(),t=>t.transform.parent.name=="Inspected time label");
                Assert.That(inspected,Is.Not.Null);Assert.That(inspected.text,Is.EqualTo("Race start · 18:00:00"));
                var curve=rect.Find("Recorded activity").GetComponent<UnityEngine.UI.Graphic>();
                Assert.That(curve.GetComponent<CanvasRenderer>(),Is.Not.Null);
                Assert.That(slider.handleRect.GetComponent<CanvasRenderer>(),Is.Not.Null);
                Assert.That(curve.raycastTarget,Is.False,"The activity curve is decorative");
                Assert.That(rect.Find("Inspected bar"),Is.Null);Assert.That(rect.Find("Inspected time"),Is.Null);
                viewType.GetMethod("Tick").Invoke(timeline,new object[]{64800000L,false,"Recorded driver",2});
                Assert.That(((RectTransform)rect.Find("Progress")).rect.width,Is.EqualTo(rect.rect.width*.75f).Within(.01));
                Assert.That(rect.Find("Progress").GetComponent<UnityEngine.UI.Image>().color.r,Is.EqualTo(1));
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.scrollHandler);
                Assert.That(slider.maxValue,Is.EqualTo(86399999),"Wheel zoom is disabled");
                Assert.That(sought,Is.EqualTo(beforeZoom),"Zooming makes no seek");
                for(int zoom=0;zoom<4;zoom++)UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.scrollHandler);
                long beforeReset=sought;
                Click(1,2);
                Assert.That(slider.maxValue,Is.EqualTo(86399999),"The second click resets full-day zoom using native event order");
                Assert.That(inspected.gameObject.activeInHierarchy,Is.True);
                Assert.That(sought,Is.EqualTo(beforeReset),"The second click resets without seeking");
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.scrollHandler);
                pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*.5f,-trackCentre)));
                Send(UnityEngine.EventSystems.ExecuteEvents.pointerDownHandler);
                pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*.25f,-trackCentre)));
                int beforeDrag=seekCount;
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.dragHandler);
                Assert.That(rect.Find("Zoom range").gameObject.activeSelf,Is.True);
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerUpHandler);
                Assert.That(slider.maxValue,Is.InRange(21598999,21600999),"Ordinary drag zooms to a quarter of the full-day view");
                Assert.That(seekCount,Is.EqualTo(beforeDrag),"A zoom range never seeks or downloads a chunk");
                Assert.That(rect.Find("Zoom range").gameObject.activeSelf,Is.False);
                viewType.GetMethod("Tick").Invoke(timeline,new object[]{86400000L,false,"Recorded driver",2});
                pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width,-trackCentre)));
                driveSeek=false;int beforeEdge=seekCount;Click(0,1);
                Assert.That(seekCount,Is.EqualTo(beforeEdge+1),"Clicking the edge still seeks when playback is outside the zoom window");
                // Seek between activity samples, proving there is no remaining bin snapping.
                pointer.position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(new Vector3(rect.rect.width*.3333f,-trackCentre)));
                driveSeek=false;Click(0,1);
                Assert.That(sought%1000,Is.Not.EqualTo(0),"Clicking the progress track does not snap to seconds or activity bins");
                driveSeek=true;
                float committed;
                typeof(Drive424ReplayRuntime).GetMethod("Seek",runtimeFlags).Invoke(runtime,new object[]{10000L});
                committed=Time.realtimeSinceStartup+.7f;while(Time.realtimeSinceStartup<committed)yield return null;
                Assert.That((double)typeof(Drive424ReplayRuntime).GetField("at",runtimeFlags).GetValue(runtime),Is.EqualTo(10000),"Seeking before a chunk's first sample also preserves the chosen instant");
                Assert.That(typeof(Drive424ReplayRuntime).GetField("request",runtimeFlags).GetValue(runtime),Is.Null);
                typeof(Drive424ReplayRuntime).GetMethod("Toggle",runtimeFlags).Invoke(runtime,null);
                yield return null;yield return null;
                Assert.That((double)typeof(Drive424ReplayRuntime).GetField("at",runtimeFlags).GetValue(runtime),Is.InRange(35000,36000),"Play from that gap resumes the next recorded sample");
                Assert.That(uiRoot.GetComponent<RectTransform>().rect.width,Is.GreaterThan(rect.rect.width*rect.lossyScale.x));
                // The selected hour becomes usable before any other hourly metadata finishes.
                long day=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/86400000*86400000-86400000;
                var order=new List<long>();bool holdBackground=true;int activeRequests=0,maximumRequests=0;
                IEnumerator IndexResponse(string url,string body,int maximum,Action<byte[]> complete) {
                    long selectedHour=long.Parse(System.Text.RegularExpressions.Regex.Match(body,"[0-9]+").Value);
                    order.Add(selectedHour);activeRequests++;maximumRequests=Math.Max(maximumRequests,activeRequests);
                    Assert.That(maximum,Is.EqualTo(512*1024));
                    while(holdBackground && selectedHour!=day+18*3600000L)yield return null;
                    yield return null;
                    complete(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Drive424RecordingIndex {
                        version=1,trackId="silverstone",hour=selectedHour,parts=Array.Empty<Drive424RecordingPart>()})));
                    activeRequests--;
                }
                RuntimeField("recordingDownloadForTests",(Func<string,string,int,Action<byte[]>,IEnumerator>)IndexResponse);
                loadedHours.Clear();RuntimeField("lastSeek",-10d);
                // Start the day at the requested time, as opening replay does.
                RuntimeField("hour",day);RuntimeField("indexDeadline",Drive424PairClient.Now+45);
                RuntimeField("index",new Drive424RecordingIndex {parts=Array.Empty<Drive424RecordingPart>()});
                viewType.GetMethod("SetHour").Invoke(timeline,new object[]{day,new Drive424RecordingIndex {parts=Array.Empty<Drive424RecordingPart>()}});
                typeof(Drive424ReplayRuntime).GetMethod("Seek",runtimeFlags).Invoke(runtime,new object[]{day+18*3600000L+5000});
                float ready=Time.realtimeSinceStartup+2;
                while(typeof(Drive424ReplayRuntime).GetField("loading",runtimeFlags).GetValue(runtime)!=null && Time.realtimeSinceStartup<ready)yield return null;
                Assert.That(order[0],Is.EqualTo(day+18*3600000L),"A seek prioritizes its own hour over earlier hours of the day");
                Assert.That(typeof(Drive424ReplayRuntime).GetField("loading",runtimeFlags).GetValue(runtime),Is.Null,"Background day indexes do not keep the player in Loading");
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.scrollHandler);
                float zoomed=slider.maxValue;
                bool holdLane=true;
                IEnumerator PlaybackLane(){while(holdLane)yield return null;}
                RuntimeField("prefetch",runtime.StartCoroutine(PlaybackLane()));
                holdBackground=false;
                for(int frame=0;frame<5;frame++)yield return null;
                int waiting=order.Count;
                for(int frame=0;frame<3;frame++)yield return null;
                Assert.That(order.Count,Is.EqualTo(waiting),"Background indexing yields the lane to playback prefetch");
                holdLane=false;RuntimeField("prefetch",null);
                for(int frame=0;frame<120 && loadedHours.Count<24;frame++)yield return null;
                Assert.That(loadedHours.Count,Is.EqualTo(24));Assert.That(order.Count,Is.EqualTo(24));
                Assert.That(maximumRequests,Is.EqualTo(1),"Progressive indexing stays serial");
                Assert.That(slider.maxValue,Is.EqualTo(zoomed),"Arriving metadata preserves the user's zoom");
                Assert.That(typeof(Drive424ReplayRuntime).GetField("request",runtimeFlags).GetValue(runtime),Is.Null,"The loading regression uses no network");
                int failures=0;
                IEnumerator FailedIndex(string url,string body,int maximum,Action<byte[]> complete){failures++;yield return null;}
                RuntimeField("recordingDownloadForTests",(Func<string,string,int,Action<byte[]>,IEnumerator>)FailedIndex);
                loadedHours.Remove(day+20*3600000L);RuntimeField("lastSeek",-10d);
                typeof(Drive424ReplayRuntime).GetMethod("Seek",runtimeFlags).Invoke(runtime,new object[]{day+20*3600000L+5000});
                for(int frame=0;frame<5;frame++)yield return null;
                Assert.That(typeof(Drive424ReplayRuntime).GetField("loading",runtimeFlags).GetValue(runtime),Is.Null);
                Assert.That(viewType.GetField("feedback",runtimeFlags).GetValue(timeline),Is.EqualTo("Unavailable"),"A failed hour must not leave Loading displayed");
                RuntimeField("lastSeek",-10d);
                typeof(Drive424ReplayRuntime).GetMethod("Seek",runtimeFlags).Invoke(runtime,new object[]{day+20*3600000L+10000});
                for(int frame=0;frame<5;frame++)yield return null;
                Assert.That(failures,Is.EqualTo(1),"Failed background hours are not retried automatically");
            } finally {runtime.Close();Object.DestroyImmediate(runtimeObject);timeline?.Dispose();Object.DestroyImmediate(uiRoot);Object.DestroyImmediate(events);}
            Object.DestroyImmediate(template);
        } finally {
            player?.Dispose(); Object.DestroyImmediate(controls); Object.DestroyImmediate(rigObject);
            Object.DestroyImmediate(staging); Object.DestroyImmediate(ground); File.Delete(path);
        }
        yield return new ExitPlayMode();
        AssetDatabase.DeleteAsset(scenePath);
    }
    [Test] public void RecordedInputCreatesTheProductionPhysicsCloneAndDisablesOwnerContact()
    {
        var staging = new GameObject("Inactive replay source"); staging.SetActive(false);
        Drive424PairClone clone = null;
        using var peer = Drive424PairClient.CreateEditorReplay();
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source = Object.Instantiate(prefab, staging.transform).GetComponent<Perrinn424CarController>();
            Assert.That(peer.AcceptEditorReplay(Motion(), Drive424PairClient.Now, 0), Is.True);
            clone = new Drive424PairClone(source, peer);
            Assert.That(clone.Car, Is.Not.Null); Assert.That(clone.Input.Client, Is.SameAs(peer));
            Assert.That(clone.Root.GetComponent<Rigidbody>().isKinematic, Is.False);
            Assert.That(clone.Input.Collisions.PhysicalContactEnabled, Is.False);
            Assert.That(clone.Input.Collisions.ReplayBot, Is.True);
            Assert.That(clone.Root.GetComponent<Drive424LiveRuntime>(), Is.Null);
        } finally { clone?.Dispose(); Object.DestroyImmediate(staging); }
    }
}
