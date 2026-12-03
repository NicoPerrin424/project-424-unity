using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VehiclePhysics;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424SetupReaderTests
    {
        float previousVolume;
        [SetUp] public void SetReferenceAudioVolume(){previousVolume=AudioListener.volume;AudioListener.volume=1;}
        [TearDown] public void RestoreAudioVolume(){AudioListener.volume=previousVolume;}
        const string Prefab="Assets/424 Setups/PERRINN 424 base.prefab";
        [Serializable] class Release {public Drive424Competition competition;}
        static Drive424OfficialSetup ReadOfficial() => JsonUtility.FromJson<Drive424OfficialSetup>(
            JsonUtility.FromJson<Release>(System.IO.File.ReadAllText("Tools/Drive424Release/release.json")).competition.setupJson);
        [Test] public void DisplayShowsAppliedChangesAndDefaultsWithoutInteractiveControls()
        {
            var root=PrefabUtility.LoadPrefabContents(Prefab);
            var ui=new GameObject("Setup test",typeof(RectTransform));DualMguTorqueMapAsset owned=null;
            try {
                var car=root.GetComponent<Perrinn424CarController>();
                owned=UnityEngine.Object.Instantiate((DualMguTorqueMapAsset)car.torqueMap);car.torqueMap=owned;
                var display=new Drive424SetupDisplay(ui.transform,car);display.Refresh();
                Assert.That(ui.GetComponentsInChildren<UnityEngine.UI.Text>()[0].text,Is.EqualTo("Default setup"));
                owned.settings.powerBalanceDrive=.6f;Drive424CarPaint.Apply(root,"sage");display.Refresh();
                var text=string.Join("|",Array.ConvertAll(ui.GetComponentsInChildren<UnityEngine.UI.Text>(),t=>t.text));
                Assert.That(text,Does.Contain("Sage").And.Contain("(White)").And.Contain("60%").And.Contain("(50)"));
                Assert.That(ui.GetComponentsInChildren<UnityEngine.UI.Selectable>(),Is.Empty);
                foreach(var graphic in ui.GetComponentsInChildren<UnityEngine.UI.Graphic>())Assert.That(graphic.raycastTarget,Is.False);
                Assert.That(display.Height,Is.LessThan(200));
                display.Place(0,400);var panel=(RectTransform)ui.transform.GetChild(0);
                Assert.That(panel.anchoredPosition.y,Is.EqualTo(-400));
            } finally {UnityEngine.Object.DestroyImmediate(ui);PrefabUtility.UnloadPrefabContents(root);if(owned)UnityEngine.Object.DestroyImmediate(owned);}
        }
        [Test] public void DisplayUsesSharedDefaultsAndRefreshesComparisonsAfterLiveUpdates()
        {
            var root=PrefabUtility.LoadPrefabContents(Prefab);
            var ui=new GameObject("Shared default HUD test",typeof(RectTransform));Drive424UserSetup owned=null;
            try {
                var car=root.GetComponent<Perrinn424CarController>();
                var model=new Drive424CarSetupModel();Assert.That(model.Load(car),Is.True,model.Error);
                var data=model.Data();data.tcSlipTarget=7;
                data.defaults=new Drive424DefaultSetupData {revision=new string('a',64),colourId="sage",overrideIds=new string[0],
                    values=Array.ConvertAll(Drive424DefaultCatalogue.All,d=>d.Default)};
                data.defaults.values[Drive424DefaultCatalogue.Index("tcSlipTarget")]=7;
                data.defaults.values[Drive424DefaultCatalogue.Index("packPower")]=825;
                owned=Drive424UserSetup.Apply(root,data);Drive424CarPaint.Apply(root,"sage");
                var display=new Drive424SetupDisplay(ui.transform,car);display.Refresh();
                CaptureDisplay(ui,"at-default");
                Assert.That(ui.GetComponentsInChildren<UnityEngine.UI.Text>()[0].text,Is.EqualTo("Default setup"),
                    "Inherited personal, frozen and paint defaults are not setup differences");
                car.tractionSlipTarget=8;display.Refresh();
                string Text()=>string.Join("|",Array.ConvertAll(ui.GetComponentsInChildren<UnityEngine.UI.Text>(),t=>t.text));
                CaptureDisplay(ui,"personal");
                Assert.That(Text(),Does.Contain("8%").And.Contain("(7)").And.Not.Contain("(10)"));
                var next=JsonUtility.FromJson<Drive424DefaultSetupData>(JsonUtility.ToJson(data.defaults));
                next.revision=new string('b',64);next.values[Drive424DefaultCatalogue.Index("tcSlipTarget")]=6;
                car.GetComponent<Drive424DefaultSetup>().UpdateDefaults(next);display.Refresh();
                Assert.That(car.tractionSlipTarget,Is.EqualTo(8),"A personal adjustment survives the live baseline update");
                Assert.That(Text(),Does.Contain("8%").And.Contain("(6)").And.Not.Contain("(7)"));
                car.tractionSlipTarget=6;display.Refresh();
                Assert.That(Text(),Is.EqualTo("Default setup"),"Previously pooled difference rows must disappear");
                Drive424CarPaint.Apply(root,"white");display.Refresh();
                Assert.That(Text(),Does.Contain("White").And.Contain("(Sage)"));
                owned.Dispose();owned=null;car.tractionSlipTarget=7;Drive424CarPaint.Apply(root,"white");display.Refresh();
                Assert.That(Text(),Does.Contain("7%").And.Contain("(10)"),"Without shared defaults, retain the built-in baseline");
            } finally {if(owned)owned.Dispose();UnityEngine.Object.DestroyImmediate(ui);PrefabUtility.UnloadPrefabContents(root);}
        }
        static void CaptureDisplay(GameObject ui,string state)
        {
            string output=Environment.GetEnvironmentVariable("DRIVE424_SETUP_HUD_PROOF");
            if(string.IsNullOrEmpty(output))return;
            System.IO.Directory.CreateDirectory(output);
            var cameraObject=new GameObject("Setup HUD capture",typeof(Camera));var camera=cameraObject.GetComponent<Camera>();
            var canvas=ui.AddComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=1;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color32(14,20,25,255);camera.cullingMask=1<<31;
            try {
                foreach(var t in ui.GetComponentsInChildren<Transform>(true))t.gameObject.layer=31;
                foreach(int width in new[]{1600,390}) {
                    int height=width==1600?900:844;var texture=new RenderTexture(width,height,24);
                    var pixels=new Texture2D(width,height,TextureFormat.RGB24,false);var previous=RenderTexture.active;
                    try {
                        camera.targetTexture=texture;Canvas.ForceUpdateCanvases();camera.Render();RenderTexture.active=texture;
                        pixels.ReadPixels(new Rect(0,0,width,height),0,0);pixels.Apply();
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,state+"-"+width+".png"),pixels.EncodeToPNG());
                    } finally {camera.targetTexture=null;RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(texture);UnityEngine.Object.DestroyImmediate(pixels);}
                }
            } finally {UnityEngine.Object.DestroyImmediate(canvas);UnityEngine.Object.DestroyImmediate(cameraObject);}
        }
        [Test] public void AppliedSnapshotMatchesServerHashAndRejectsChanges()
        {
            var baseline=ReadOfficial();
            // The cross-language historical fingerprint vector is independent of the current published baseline.
            baseline.runtimeSetup.frontFlapAngleStatic=2.5f;
            baseline.runtimeSetup.hydraulicBrakeBalance=.63f;baseline.runtimeSetup.throttlePedalShape=1.9f;
            var applied=new Drive424LapSetup {colourId="sage",runtimeSetup=baseline.runtimeSetup,reverseGearLimiter=baseline.reverseGearLimiter};
            Assert.That(applied.Fingerprint(),Is.EqualTo("d51746a9c9f910a936b3896e6495cd4b751be922a395911bf8bd8fd9b47cb230"));
            var copy=JsonUtility.FromJson<Drive424LapSetup>(JsonUtility.ToJson(applied));
            Assert.That(copy.Matches(applied.runtimeSetup,applied.reverseGearLimiter,"sage"),Is.True);
            copy.runtimeSetup.powerBalanceDrive=.6f;
            Assert.That(copy.Matches(applied.runtimeSetup,applied.reverseGearLimiter,"sage"),Is.False);
            Assert.That(applied.Matches(applied.runtimeSetup,applied.reverseGearLimiter,"white"),Is.False);
            applied.schemaVersion=2;applied.tcSlipTarget=15;applied.tcStrength=75;
            Assert.That(applied.Fingerprint(),Is.EqualTo("fe2e8bc162767569d14640292ce302a58ec910dbc54fcaac37c6f528a3234877"));
            applied.schemaVersion=3;applied.tcStrength=25;applied.brakingSlipTarget=7;applied.brakingStrength=75;
            Assert.That(applied.Fingerprint(),Is.EqualTo("6965cbd541b9bc0a2f38f8c6b3ce57632766ea988c4ad35913b7a4aee4020c35"));
            Assert.That(applied.Matches(applied.runtimeSetup,applied.reverseGearLimiter,"sage",15,25,7,75),Is.True);
            Assert.That(applied.Matches(applied.runtimeSetup,applied.reverseGearLimiter,"sage",15,25,8,75),Is.False);
            applied.schemaVersion=4;applied.pushrodFront=41;applied.pushrodRear=54;
            Assert.That(applied.Fingerprint(),Is.EqualTo("42cdfb8f7a310d9364d0c31bc674901edc3a120ae8803ccef1a91e2d64e4daba"));
            Assert.That(applied.Matches(applied.runtimeSetup,applied.reverseGearLimiter,"sage",15,25,7,75,41,54),Is.True);
            Assert.That(applied.Matches(applied.runtimeSetup,applied.reverseGearLimiter,"sage",15,25,7,75,42,54),Is.False);
            applied.schemaVersion=5;
            Assert.That(applied.Fingerprint(),Is.EqualTo("41621cfe9f06e6336d1b8d28669097bf4dfbe71feb599cd974159c67fcf65b1b"));
            applied.schemaVersion=4;
            applied.pushrodFront=40.5f;Assert.That(applied.Fingerprint(),Is.Null);applied.pushrodFront=41;
            applied.brakingStrength=95;Assert.That(applied.Fingerprint(),Is.Null);applied.brakingStrength=75;
            applied.tcSlipTarget=21;Assert.That(applied.Fingerprint(),Is.Null);
            applied.colourId="unknown";Assert.That(applied.Fingerprint(),Is.Null);
        }
        [Test] public void RightWheelChangesAreDetectedAndDisplayed()
        {
            var root=PrefabUtility.LoadPrefabContents(Prefab);
            try {
                var reader=new Drive424SetupReader(root.GetComponent<Perrinn424CarController>());
                Assert.That(reader.Capture(),Is.True);
                reader.FrontRight.suspensionTravel.offset=.041f;
                Assert.That(reader.Capture(),Is.True);Assert.That(reader.FrozenMatches,Is.False,"Asymmetric shim changes cannot enter permitted lap evidence");
                Assert.That(reader.Values[Array.FindIndex(Drive424SetupCatalogue.All,d=>d.Id=="pushrodFront")],Is.EqualTo(41));
                reader.FrontRight.suspensionTravel.offset=.04f;
                reader.FrontRight.unsprungMass=42;
                Assert.That(reader.Capture(),Is.True);Assert.That(reader.FrozenMatches,Is.False);
                int mass=Array.FindIndex(Drive424SetupCatalogue.All,d=>d.Id=="unsprungFront");
                Assert.That(reader.Values[mass],Is.EqualTo(42));
            } finally {PrefabUtility.UnloadPrefabContents(root);}
        }
        [Test] public void WeightDistributionStaysConstantAsCarMovesAroundCircuit()
        {
            var root=PrefabUtility.LoadPrefabContents(Prefab);
            var parent=new GameObject("Circuit origin");
            try {
                var car=root.GetComponent<Perrinn424CarController>();
                var reader=new Drive424SetupReader(car);
                Assert.That(reader.Capture(),Is.True,reader.Error);
                float baseline=reader.WeightDistribution;
                var entry=Array.Find(Drive424SetupCatalogue.All,d=>d.Id=="weightDistribution");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(parent,root.scene);
                root.transform.SetParent(parent.transform,false);
                parent.transform.SetPositionAndRotation(new Vector3(-3200,80,5100),Quaternion.Euler(4,37,2));
                for(int i=0;i<32;i++) {
                    root.transform.SetLocalPositionAndRotation(new Vector3(i*217,30,i*-311),Quaternion.Euler(i*3,i*17,i*2));
                    Assert.That(reader.Capture(),Is.True,reader.Error);
                    Assert.That(reader.WeightDistribution,Is.EqualTo(baseline).Within(.00001f),"Pose "+i);
                    Assert.That(entry.Matches(reader.WeightDistribution),Is.True,"Pose "+i);
                    Assert.That(reader.FrozenMatches,Is.True,"Pose "+i);
                }
                car.centerOfMass.localPosition+=new Vector3(0,0,.01f);
                Assert.That(reader.Capture(),Is.True,reader.Error);
                Assert.That(entry.Matches(reader.WeightDistribution),Is.False,"An actual centre-of-mass change must still be detected");
                Assert.That(reader.FrozenMatches,Is.False);
            } finally {
                root.transform.SetParent(null,false);
                PrefabUtility.UnloadPrefabContents(root);
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }
        [Test] public void AuthoredCarMatchesEveryCatalogueDefault()
        {
            var root=PrefabUtility.LoadPrefabContents(Prefab);
            try {
                var reader=new Drive424SetupReader(root.GetComponent<Perrinn424CarController>());
                Assert.That(reader.Capture(),Is.True,reader.Error);
                for(int i=0;i<Drive424SetupCatalogue.All.Length;i++) {
                    var d=Drive424SetupCatalogue.All[i];
                    Assert.That(d.Matches(reader.Values[i]),Is.True,d.Id+" actual="+reader.Values[i]+" default="+d.Default);
                }
                Assert.That(reader.FrozenMatches,Is.True);
                Assert.That(reader.ColourId,Is.EqualTo("white"));
            } finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        [Test] public void RuntimeMapAndActualPaintAreReadWithoutChangingAuthoringAssets()
        {
            var root=PrefabUtility.LoadPrefabContents(Prefab);DualMguTorqueMapAsset owned=null;
            try {
                var car=root.GetComponent<Perrinn424CarController>();var original=car.torqueMap;
                owned=UnityEngine.Object.Instantiate((DualMguTorqueMapAsset)original);car.torqueMap=owned;
                owned.settings.powerBalanceDrive=.6f;
                Drive424CarPaint.Apply(root,"sage");
                var reader=new Drive424SetupReader(car);Assert.That(reader.Capture(),Is.True);
                int drive=Array.FindIndex(Drive424SetupCatalogue.All,d=>d.Id=="drive");
                Assert.That(reader.Values[drive],Is.EqualTo(60).Within(.0001f));
                Assert.That(reader.ColourId,Is.EqualTo("sage"));Assert.That(reader.FrozenMatches,Is.True);
                car.torqueMap=null;Assert.That(reader.Capture(),Is.False);Assert.That(reader.Error,Is.Not.Empty);
            } finally { PrefabUtility.UnloadPrefabContents(root);if(owned)UnityEngine.Object.DestroyImmediate(owned); }
        }
    }
}
