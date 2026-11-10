using NUnit.Framework;
using Cinemachine;
using EdyCommonTools;
using System.Reflection;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Perrinn424.CameraSystem;
namespace Perrinn.Drive424.EditorTools {
 public class Drive424PhysicsCameraTests {
  [Test] public void SelectableModesKeepOnlyRearPhysicsWithoutChangingSerializedIndices() {
   Assert.That(CameraController.SelectableModes, Is.EqualTo(new[] {CameraController.Mode.Driver,
    CameraController.Mode.SmoothFollow,CameraController.Mode.Orbit,CameraController.Mode.OrbitFixed,
    CameraController.Mode.Tv,CameraController.Mode.PhysicsRear}));
   Assert.That((int)CameraController.Mode.PhysicsFront,Is.EqualTo(6));
   Assert.That((int)CameraController.Mode.PhysicsRear,Is.EqualTo(7));
   Assert.That((int)CameraController.Mode.Tv,Is.EqualTo(8));
   Assert.That(CameraController.IsModeAvailable(CameraController.Mode.PhysicsFront),Is.False);
   Assert.That(CameraController.IsModeAvailable(CameraController.Mode.PhysicsRear),Is.True);
   Assert.Throws<System.NotSupportedException>(()=>((System.Collections.Generic.IList<CameraController.Mode>)CameraController.SelectableModes).Add(CameraController.Mode.PhysicsFront));
  }
  [Test] public void CameraCycleSkipsFrontPhysicsAndWrapsAfterRearPhysics() {
   using(var fixture=new CameraFixture()) {
    Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.Driver));
    for(int i=1;i<=CameraController.SelectableModes.Count;i++) {
     fixture.controller.NextMode();var expected=CameraController.SelectableModes[i%CameraController.SelectableModes.Count];
     Assert.That(fixture.controller.CurrentMode,Is.EqualTo(expected));
     Assert.That(fixture.front.activeSelf,Is.False);
     Assert.That(fixture.rear.activeSelf,Is.EqualTo(expected==CameraController.Mode.PhysicsRear));
    }
    LogAssert.NoUnexpectedReceived();
   }
  }
  [Test] public void LegacyFrontRequestsSelectRearAndUnavailableRequestsDoNotBreakTheCycle() {
   using(var fixture=new CameraFixture()) {
    fixture.controller.SetMode(CameraController.Mode.PhysicsFront);
    Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.PhysicsRear));
    Assert.That(fixture.front.activeSelf,Is.False);Assert.That(fixture.rear.activeSelf,Is.True);
    fixture.controller.SetMode((CameraController.Mode)99);
    fixture.controller.SetMode(CameraController.Mode.Free);
    Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.PhysicsRear));
    fixture.controller.NextMode();Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.Driver));
    Assert.That(fixture.rear.activeSelf,Is.False);LogAssert.NoUnexpectedReceived();
   }
  }
  [Test] public void CloneTvViewHidesOnlyCarOneForTvAndPreservesCameraSettings() {
   using(var fixture=new CameraFixture()) {
    var source=GameObject.CreatePrimitive(PrimitiveType.Cube);
    var clone=GameObject.CreatePrimitive(PrimitiveType.Cube);
    var target=new GameObject("Unchanged TV target");
    var virtualCameraObject=new GameObject("TV shot");
    try {
     var shot=virtualCameraObject.AddComponent<CinemachineVirtualCamera>();shot.LookAt=target.transform;
     shot.Follow=source.transform;
     var sourceRenderer=source.GetComponent<Renderer>();var cloneRenderer=clone.GetComponent<Renderer>();
     var camera=fixture.controller.mainCamera;camera.fieldOfView=37;
     using(var view=new Perrinn.Drive424.Editor.Drive424CloneTvView(source)) {
      view.BeginCamera(camera);Assert.That(sourceRenderer.forceRenderingOff,Is.False);
      fixture.controller.SetMode(CameraController.Mode.Tv);
      view.BeginCamera(camera);
      Assert.That(sourceRenderer.forceRenderingOff,Is.True);
      Assert.That(cloneRenderer.forceRenderingOff,Is.False);
      Assert.That(source.activeSelf,Is.True);
      Assert.That(shot.LookAt,Is.EqualTo(target.transform));Assert.That(shot.Follow,Is.EqualTo(source.transform));
      Assert.That(camera.fieldOfView,Is.EqualTo(37));
      view.EndCamera(camera);Assert.That(sourceRenderer.forceRenderingOff,Is.False);
      view.BeginCamera(camera);Assert.That(sourceRenderer.forceRenderingOff,Is.True);
      // A different camera, including Scene view, still sees car one.
      view.BeginCamera(null);Assert.That(sourceRenderer.forceRenderingOff,Is.False);
      fixture.controller.SetMode(CameraController.Mode.Driver);
      view.BeginCamera(camera);Assert.That(sourceRenderer.forceRenderingOff,Is.False);
      fixture.controller.SetMode(CameraController.Mode.Tv);
      view.BeginCamera(camera);
     }
     Assert.That(sourceRenderer.forceRenderingOff,Is.False,"Removing the clone restores visibility even during a render");
     sourceRenderer.forceRenderingOff=true;
     using(var view=new Perrinn.Drive424.Editor.Drive424CloneTvView(source)) {
      view.BeginCamera(camera);view.EndCamera(camera);
      Assert.That(sourceRenderer.forceRenderingOff,Is.True,"Preserve an already hidden renderer");
     }
    } finally {Object.DestroyImmediate(source);Object.DestroyImmediate(clone);Object.DestroyImmediate(target);Object.DestroyImmediate(virtualCameraObject);}
    LogAssert.NoUnexpectedReceived();
   }
  }
  sealed class CameraFixture:System.IDisposable {
   readonly GameObject host,system;public readonly GameObject front,rear;public readonly CameraController controller;
   public CameraFixture() {
    host=new GameObject("Camera choices");host.SetActive(false);
    system=new GameObject("Inactive output rig");system.SetActive(false);
    system.AddComponent<VPCameraController>();system.AddComponent<CinemachineBrain>();
    var cameraObject=new GameObject("Main camera");cameraObject.transform.SetParent(system.transform);
    var camera=cameraObject.AddComponent<Camera>();cameraObject.AddComponent<CameraFovController>();
    front=new GameObject("Retired front physics");front.transform.SetParent(host.transform);
    rear=new GameObject("Rear physics");rear.transform.SetParent(host.transform);
    controller=host.AddComponent<CameraController>();controller.tvCameraSystem=system.transform;
    controller.mainCamera=camera;controller.physicsCameraFront=front;controller.physicsCameraRear=rear;
    host.SetActive(true);
    typeof(CameraController).GetMethod("OnEnable",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(controller,null);
   }
   public void Dispose(){Object.DestroyImmediate(host);Object.DestroyImmediate(system);}
  }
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
