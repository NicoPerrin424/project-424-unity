using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VehiclePhysics;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424SuspensionTests
    {
        [Test] public void ForceGraphMatchesInstalledPhysicsIncludingBumpStopContact() {
            foreach(var axle in new[]{0,1})foreach(float travel in new[]{axle==0?65:90,150})foreach(float bump in new[]{0,40})
                foreach(float progression in new[]{0,2,3.1f})foreach(float fraction in new[]{0,.25f,.75f,1}) {
                    float rate=axle==0?230:200,x=travel*fraction;
                    var wheel=new KinematicWheel();
                    wheel.suspensionState.contactDepth=x/1000;
                    wheel.suspensionState.bumpContactDepth=(x-travel+bump)/1000;
                    var damper=new KinematicWheel.SuspensionDamper {springRate=rate*1000,bumpStopRate=progression*1000000,preloadDistance=0};
                    wheel.ComputeSuspensionForces(damper,rate*1000,0);
                    Assert.That(Drive424SetupMath.suspensionValue(x,rate,true,travel,bump,progression,0),
                        Is.EqualTo(wheel.suspensionState.springForce).Within(.02),"Static force must match the installed VPP solver");
                }
        }
        [Test] public void SuspensionAppliesMirroredValuesAndRestoresEveryCorner() {
            var root=PrefabUtility.LoadPrefabContents("Assets/424 Setups/PERRINN 424 base.prefab");
            try {
                var car=root.GetComponent<Perrinn424CarController>();var reader=new Drive424SetupReader(car);
                Assert.That(reader.Capture(),Is.True,reader.Error);
                var original=new Drive424SuspensionSetup();original.CaptureSuspension(reader);
                var model=new Drive424CarSetupModel();Assert.That(model.Load(car),Is.True,model.Error);
                var before=Drive424LapSetup.Capture(car,reader);string hash=before.Fingerprint();Assert.That(hash,Is.Not.Null);
                model.Values["travelFront"]=75;model.Values["travelRear"]=105;model.Values["springFront"]=260;model.Values["springRear"]=220;
                model.Values["bumpStopFront"]=45;model.Values["bumpStopRear"]=50;model.Values["bumpRateFront"]=3.1f;model.Values["bumpRateRear"]=4;
                Assert.That(model.Apply(),Is.True,model.Error);Assert.That(model.Data().SuspensionMatches(car),Is.True);
                Assert.That(reader.Capture(),Is.True);Assert.That(reader.FrozenMatches,Is.True);
                Assert.That(Drive424LapSetup.Capture(car,reader).Fingerprint(),Is.Not.EqualTo(hash));
                Assert.That(before.SuspensionMatches(car),Is.False,"Mid-lap edits must invalidate the starting setup");
                var copy=JsonUtility.FromJson<Drive424UserSetupData>(JsonUtility.ToJson(model.Data()));
                Assert.That(copy.SuspensionMatches(car),Is.True,"Saved JSON must include inherited suspension fields");
                reader.FrontRight.suspensionTravel.distance=.076f;Assert.That(reader.Capture(),Is.True);Assert.That(reader.FrozenMatches,Is.False);
                car.GetComponent<Drive424UserSetup>().Dispose();Assert.That(original.SuspensionMatches(car),Is.True);
            } finally {PrefabUtility.UnloadPrefabContents(root);}
        }
        [Test] public void InvalidValuesAreRejectedBeforeAnyApplication() {
            foreach(var change in new Action<Drive424SuspensionSetup>[] {d=>d.travelFront=54,d=>d.travelRear=151,d=>d.travelFront=65.5f,
                d=>d.springFront=99,d=>d.springRear=401,d=>d.bumpStopFront=56,d=>d.bumpStopRear=71,d=>d.bumpStopFront=.5f,
                d=>d.bumpRateFront=-1,d=>d.bumpRateRear=11,d=>d.travelFront=float.NaN,d=>d.bumpRateRear=float.PositiveInfinity}) {
                var value=new Drive424SuspensionSetup();change(value);Assert.Throws<InvalidDataException>(()=>value.ValidateSuspension());
            }
        }
    }
}
