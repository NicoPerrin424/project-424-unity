using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424FlapFlexTests
    {
        [Test] public void GraphMatchesTheExistingAerodynamicDeflectionLaw() {
            foreach(float preload in new[]{0,456,3000})foreach(float flexibility in new[]{0,.01f,.05f})
                foreach(float limit in new[]{0,7,15})foreach(float load in new[]{0,456,556,1156,3000}) {
                    float actual=Mathf.Max(-limit,Mathf.Max(0,load-preload)*-flexibility);
                    Assert.That(Drive424SetupMath.flapDeflection(load,preload,flexibility,limit),Is.EqualTo(actual).Within(.00001));
                }
        }
        [Test] public void ApplySaveReadbackAndRestorationKeepTheSignedRuntimeValues() {
            var root=PrefabUtility.LoadPrefabContents("Assets/424 Setups/PERRINN 424 base.prefab");
            try {
                var car=root.GetComponent<Perrinn424CarController>();var aero=root.GetComponentInChildren<Perrinn424Aerodynamics>();
                float preload=aero.frontFlapDeflectionPreload,flex=aero.frontFlapDeflectionStiffness,limit=aero.frontFlapDeflectionMax;
                var model=new Drive424CarSetupModel();Assert.That(model.Load(car),Is.True,model.Error);
                var reader=new Drive424SetupReader(car);Assert.That(reader.Capture(),Is.True,reader.Error);
                var before=Drive424LapSetup.Capture(car,reader);string hash=before.Fingerprint();
                model.Values["flapPreload"]=600;model.Values["flapStiffness"]=.02f;model.Values["flapDeflectionLimit"]=8;
                Assert.That(model.Apply(),Is.True,model.Error);
                Assert.That(aero.frontFlapDeflectionPreload,Is.EqualTo(600));Assert.That(aero.frontFlapDeflectionStiffness,Is.EqualTo(-.02f));
                Assert.That(aero.frontFlapDeflectionMax,Is.EqualTo(-8));
                Assert.That(reader.Capture(),Is.True);Assert.That(reader.FrozenMatches,Is.True);
                Assert.That(Drive424LapSetup.Capture(car,reader).Fingerprint(),Is.Not.EqualTo(hash));
                var official=JsonUtility.FromJson<Drive424OfficialSetup>(JsonUtility.ToJson(new Drive424OfficialSetup {runtimeSetup=before.runtimeSetup,reverseGearLimiter=before.reverseGearLimiter}));
                var current=Drive424LapSetup.Capture(car,reader);
                Assert.That(Drive424LapSetup.Permitted(official,current.runtimeSetup,current.reverseGearLimiter,schemaVersion:5),Is.True);
                Assert.That(Drive424LapSetup.Permitted(official,current.runtimeSetup,current.reverseGearLimiter,schemaVersion:4),Is.False);
                var saved=JsonUtility.FromJson<Drive424UserSetupData>(JsonUtility.ToJson(model.Data()));
                Assert.That(saved.flapStiffness,Is.EqualTo(.02f));Assert.That(saved.Matches(current.runtimeSetup,car),Is.True);
                model.Values["flapStiffness"]=.05f;Assert.That(model.Apply(),Is.True,model.Error);
                Assert.That(JsonUtility.ToJson(model.Data()),Does.Contain("\"flapStiffness\":0.05"));
                car.GetComponent<Drive424UserSetup>().Dispose();
                Assert.That(aero.frontFlapDeflectionPreload,Is.EqualTo(preload));Assert.That(aero.frontFlapDeflectionStiffness,Is.EqualTo(flex));
                Assert.That(aero.frontFlapDeflectionMax,Is.EqualTo(limit));
            } finally {PrefabUtility.UnloadPrefabContents(root);}
        }
    }
}
