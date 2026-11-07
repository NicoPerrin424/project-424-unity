using NUnit.Framework;
using System.Reflection;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Perrinn424.CameraSystem;
namespace Perrinn.Drive424.EditorTools {
 public class Drive424PhysicsCameraTests {
  [Test] public void MissingBodyOrWheelReferencesDoNotStopTheRemainingPhysicsViewSetup() {
   var host=new GameObject("Camera mode test");host.SetActive(false);
   var body=new GameObject("Body");var wheelHost=new GameObject("Wheel");wheelHost.SetActive(false);
   try {
    var wheel=wheelHost.AddComponent<VPKinematicWheelCollider>();
    var mode=host.AddComponent<PhysicsCameraMode>();
    mode.disableGameObjects=new[]{null,body};mode.wheelsToShowGizmos=new[]{null,wheel};
    host.SetActive(true);typeof(PhysicsCameraMode).GetMethod("OnEnable",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(mode,null);Assert.That(body.activeSelf,Is.False);Assert.That(wheel.alwaysShowGizmos,Is.True);
    typeof(PhysicsCameraMode).GetMethod("OnDisable",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(mode,null);host.SetActive(false);Assert.That(body.activeSelf,Is.True);Assert.That(wheel.alwaysShowGizmos,Is.False);
    LogAssert.NoUnexpectedReceived();
   } finally {Object.DestroyImmediate(host);Object.DestroyImmediate(body);Object.DestroyImmediate(wheelHost);}
  }
  [Test] public void MissingOptionalArraysDoNotThrowWhenSwitchingModes() {
   var host=new GameObject("Empty camera mode test");host.SetActive(false);
   try {
    var mode=host.AddComponent<PhysicsCameraMode>();mode.disableGameObjects=null;mode.wheelsToShowGizmos=null;
    host.SetActive(true);typeof(PhysicsCameraMode).GetMethod("OnEnable",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(mode,null);typeof(PhysicsCameraMode).GetMethod("OnDisable",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(mode,null);host.SetActive(false);LogAssert.NoUnexpectedReceived();
   } finally {Object.DestroyImmediate(host);}
  }
 }
}
