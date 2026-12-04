using NUnit.Framework;
using UnityEditor;
using System.Linq;
using Cinemachine;
using EdyCommonTools;
using System.Reflection;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Perrinn424.CameraSystem;
namespace Perrinn.Drive424.EditorTools {
 public class Drive424PhysicsCameraTests {
  [Test] public void SelectableModesSkipRedundantOrbitAndFrontPhysicsWithoutChangingSerializedIndices() {
   Assert.That(CameraController.SelectableModes, Is.EqualTo(new[] {CameraController.Mode.Driver,
    CameraController.Mode.SmoothFollow,CameraController.Mode.PhysicsRear,CameraController.Mode.Tv,CameraController.Mode.Drone}));
   Assert.That((int)CameraController.Mode.Orbit,Is.EqualTo(2));
   Assert.That(CameraController.IsModeAvailable(CameraController.Mode.Orbit),Is.False);
   Assert.That(CameraController.IsModeAvailable(CameraController.Mode.OrbitFixed),Is.False);
   Assert.That((int)CameraController.Mode.PhysicsFront,Is.EqualTo(6));
   Assert.That((int)CameraController.Mode.PhysicsRear,Is.EqualTo(7));
   Assert.That((int)CameraController.Mode.Tv,Is.EqualTo(8));
   Assert.That((int)CameraController.Mode.Drone,Is.EqualTo(9));
   Assert.That(CameraController.IsModeAvailable(CameraController.Mode.PhysicsFront),Is.False);
   Assert.That(CameraController.IsModeAvailable(CameraController.Mode.PhysicsRear),Is.True);
   Assert.Throws<System.NotSupportedException>(()=>((System.Collections.Generic.IList<CameraController.Mode>)CameraController.SelectableModes).Add(CameraController.Mode.PhysicsFront));
  }
  [Test] public void CameraCycleUsesCockpitFollowPhysicsTvDrone() {
   using(var fixture=new CameraFixture()) {
    Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.Driver));
    for(int i=1;i<=CameraController.SelectableModes.Count;i++) {
     fixture.controller.NextMode();var expected=CameraController.SelectableModes[i%CameraController.SelectableModes.Count];
     Assert.That(fixture.controller.CurrentMode,Is.EqualTo(expected));
     Assert.That(fixture.front.activeSelf,Is.False);
     bool external=expected==CameraController.Mode.SmoothFollow||expected==CameraController.Mode.PhysicsRear||expected==CameraController.Mode.Drone;
     Assert.That(fixture.rear.activeSelf,Is.EqualTo(external));
     Assert.That(fixture.rear.GetComponent<PhysicsCameraMode>().isActiveAndEnabled,
      Is.EqualTo(expected==CameraController.Mode.PhysicsRear));
     if(external) Assert.That(fixture.controller.tvCameraSystem.GetComponent<VPCameraController>().customCameraIndex,Is.EqualTo(7));
    }
    LogAssert.NoUnexpectedReceived();
   }
  }
  [TestCase(CameraController.Mode.Orbit)] [TestCase(CameraController.Mode.OrbitFixed)]
  public void RetiredOrbitRequestsUseUnifiedFollowAndContinueWithPhysics(CameraController.Mode retired) {
   using(var fixture=new CameraFixture()) {
    fixture.controller.SetMode(retired);
    Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.SmoothFollow));
    fixture.controller.NextMode();
    Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.PhysicsRear));
   }
  }
  [Test] public void DroneOwnsTheExternalPoseAndRestoresTheNormalLensAcrossTvAndCockpit() {
   using(var fixture=new CameraFixture()) {
    var focus=new GameObject("Drone focus");
    try {
     var config=focus.AddComponent<VPCameraTarget>();config.lookAtPoint=focus.transform;
     config.useCustomCameras=true;config.viewDistance=8f;config.viewHeight=1.6f;
     var rig=fixture.controller.tvCameraSystem.GetComponent<VPCameraController>();
     rig.driver.SetTargetConfig(config);
     float original=fixture.controller.mainCamera.fieldOfView;
     fixture.controller.SetMode(CameraController.Mode.Tv);fixture.controller.mainCamera.fieldOfView=12f;
     fixture.controller.NextMode();
     Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.Drone));
     rig.driver.Update(rig.transform,fixture.rear.transform,0f);
     Assert.That(Vector3.Distance(rig.transform.position,fixture.controller.droneControls.closeOffset),Is.LessThan(.001f));
     Assert.That(fixture.controller.mainCamera.fieldOfView,Is.EqualTo(42f));
     Assert.That(rig.enabled,Is.True);
     Assert.That(rig.GetComponent<CinemachineBrain>().enabled,Is.False);
     fixture.controller.NextMode();Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.Driver));
     Assert.That(fixture.controller.mainCamera.fieldOfView,Is.EqualTo(original));
     fixture.controller.SetMode(CameraController.Mode.Drone);rig.driver.Update(rig.transform,fixture.rear.transform,0f);
     fixture.controller.SetMode(CameraController.Mode.Tv);fixture.controller.mainCamera.fieldOfView=15f;
     fixture.controller.SetMode(CameraController.Mode.SmoothFollow);
     Assert.That(fixture.controller.mainCamera.fieldOfView,Is.EqualTo(original),"Drone FoV must never replace the saved driving lens");
    } finally {Object.DestroyImmediate(focus);}
   }
  }
  [Test] public void DroneKeepsMinimumStandoffAroundObstructionsAndIgnoresVehicleColliders() {
   using(var fixture=new CameraFixture()) {
    var focus=new GameObject("Obstructed drone focus");var wall=GameObject.CreatePrimitive(PrimitiveType.Cube);
    try {
     var config=focus.AddComponent<VPCameraTarget>();config.lookAtPoint=focus.transform;
     var rig=fixture.controller.tvCameraSystem.GetComponent<VPCameraController>();rig.driver.SetTargetConfig(config);
     fixture.controller.SetMode(CameraController.Mode.Drone);
     var desired=fixture.controller.droneControls.closeOffset;var origin=Vector3.up*2f;
     wall.transform.position=Vector3.Lerp(origin,desired,.5f);wall.transform.localScale=Vector3.one*3f;
     Physics.SyncTransforms();rig.driver.Update(rig.transform,fixture.rear.transform,0f);
     Assert.That(Vector3.Distance(rig.transform.position,focus.transform.position),Is.GreaterThanOrEqualTo(5f));
     Assert.That(Vector3.Distance(rig.transform.position,focus.transform.position),Is.LessThan(desired.magnitude));
     wall.layer=LayerMask.NameToLayer("Vehicles");Physics.SyncTransforms();
     ((SharedOrbitCameraMode)rig.driver).ResetDrone();
     rig.driver.Update(rig.transform,fixture.rear.transform,0f);
     Assert.That(Vector3.Distance(rig.transform.position,desired),Is.LessThan(.001f));
    } finally {Object.DestroyImmediate(focus);Object.DestroyImmediate(wall);}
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
    fixture.controller.NextMode();Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.Tv));
    Assert.That(fixture.rear.activeSelf,Is.False);LogAssert.NoUnexpectedReceived();
   }
  }
  [Test] public void DroneObstructionChangesRespectTheRenderedDistanceSpeedLimit() {
   using(var fixture=new CameraFixture()) {
    var focus=new GameObject("Continuous drone focus");var wall=GameObject.CreatePrimitive(PrimitiveType.Cube);
    try {
     wall.transform.position=Vector3.one*1000f;
     var config=focus.AddComponent<VPCameraTarget>();config.lookAtPoint=focus.transform;
     var rig=fixture.controller.tvCameraSystem.GetComponent<VPCameraController>();rig.driver.SetTargetConfig(config);
     fixture.controller.SetMode(CameraController.Mode.Drone);
     Physics.SyncTransforms();rig.driver.Update(rig.transform,fixture.rear.transform,0f);
     var previous=rig.transform.position;
     wall.transform.position=Vector3.Lerp(Vector3.up*2f,previous,.5f);wall.transform.localScale=Vector3.one*3f;
     Physics.SyncTransforms();rig.driver.Update(rig.transform,fixture.rear.transform,0f);
     Assert.That(Vector3.Distance(rig.transform.position,previous),Is.LessThanOrEqualTo(12.1f*Time.deltaTime+.001f),"The final output must not bypass the distance filter");
     previous=rig.transform.position;
     wall.transform.position=Vector3.one*1000f;Physics.SyncTransforms();rig.driver.Update(rig.transform,fixture.rear.transform,0f);
     Assert.That(Vector3.Distance(rig.transform.position,previous),Is.LessThanOrEqualTo(12.1f*Time.deltaTime+.001f));
    } finally {Object.DestroyImmediate(focus);Object.DestroyImmediate(wall);}
   }
  }
  [Test] public void PhysicsBodyIsHalfTransparentAndRestoresWithoutChangingWheelsOrAssets() {
   var staging=new GameObject("Inactive transparency fixture");staging.SetActive(false);
   try {
    var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
    var car=Object.Instantiate(prefab,staging.transform);
    var body=car.transform.Find("424 Onshape Body");Assert.That(body,Is.Not.Null);
    var renderers=body.GetComponentsInChildren<Renderer>(true);
    var originals=renderers.Select(r=>r.sharedMaterials).ToArray();
    var shadows=renderers.Select(r=>r.shadowCastingMode).ToArray();
    var wheels=car.GetComponentsInChildren<Renderer>(true).Where(r=>!r.transform.IsChildOf(body)).ToArray();
    var wheelMaterials=wheels.Select(r=>r.sharedMaterials).ToArray();
    var mode=car.GetComponentsInChildren<PhysicsCameraMode>(true).First(m=>m.name.Contains("Rear"));
    var flags=BindingFlags.Instance|BindingFlags.NonPublic;
    for(int cycle=0;cycle<2;cycle++) {
     typeof(PhysicsCameraMode).GetMethod("OnEnable",flags).Invoke(mode,null);
     typeof(PhysicsCameraMode).GetMethod("OnEnable",flags).Invoke(mode,null);
     for(int i=0;i<renderers.Length;i++) {
      var materials=renderers[i].sharedMaterials;
      for(int j=0;j<materials.Length;j++) {
       if(materials[j].shader.name=="Standard") {
        Assert.That(materials[j],Is.Not.SameAs(originals[i][j]));
        Assert.That(materials[j].color.a,Is.EqualTo(originals[i][j].color.a*.5f).Within(.0001f));
        Assert.That(materials[j].GetInt("_ZWrite"),Is.Zero);
        Assert.That(materials[j].IsKeywordEnabled("_ALPHABLEND_ON"),Is.True);
       } else Assert.That(materials[j],Is.SameAs(originals[i][j]));
      }
     }
     for(int i=0;i<wheels.Length;i++)Assert.That(wheels[i].sharedMaterials,Is.EqualTo(wheelMaterials[i]));
     var bySource=new System.Collections.Generic.Dictionary<Material,Material>();
     for(int i=0;i<renderers.Length;i++) {
      var materials=renderers[i].sharedMaterials;
      for(int j=0;j<materials.Length;j++) {
       var source=originals[i][j];if(!source||source.shader.name!="Standard")continue;
       if(bySource.TryGetValue(source,out var existing))Assert.That(materials[j],Is.SameAs(existing));
       else bySource.Add(source,materials[j]);
      }
     }
     var temporary=bySource.Values.ToArray();
     typeof(PhysicsCameraMode).GetMethod("OnDisable",flags).Invoke(mode,null);
     for(int i=0;i<renderers.Length;i++) {
      Assert.That(renderers[i].sharedMaterials,Is.EqualTo(originals[i]));
      Assert.That(renderers[i].shadowCastingMode,Is.EqualTo(shadows[i]));
     }
     Assert.That(temporary.All(m=>!m),Is.True,"Temporary materials must be released after each view");
    }
   } finally {Object.DestroyImmediate(staging);}
  }
  [Test] public void SharedOrbitFiltersOnlyCarReferenceBeforeApplyingUserControls() {
   using(var fixture=new CameraFixture()) {
    var focus=new GameObject("Single car pivot");
    try {
     var config=focus.AddComponent<VPCameraTarget>();config.lookAtPoint=focus.transform;
     config.useCustomCameras=true;config.viewDistance=8f;config.viewHeight=1.6f;config.viewMinAngle=-90;
     var rig=fixture.controller.tvCameraSystem.GetComponent<VPCameraController>();var output=rig.transform;
     rig.driver.Initialize(output);rig.driver.SetTargetConfig(config);
     fixture.controller.SetMode(CameraController.Mode.SmoothFollow);
     rig.driver.Update(output,fixture.rear.transform,0f);
     Assert.That(rig.driver,Is.TypeOf<SharedOrbitCameraMode>());
     Assert.That(Vector3.Distance(output.position,new Vector3(0,1.28f,-6.4f)),Is.LessThan(.001f));
     var orbit=((SharedOrbitCameraMode)rig.driver).Orbit;
     var referenceFilter=new SharedOrbitPoseFilter();
     referenceFilter.Apply(new Pose(focus.transform.position,orbit.Heading),0f,orbit.SurfaceUp);
     // This reference used to contribute its own position/angle corrections.
     fixture.rear.transform.SetPositionAndRotation(new Vector3(100,100,100),Quaternion.Euler(40,70,20));
     focus.transform.position=new Vector3(0,2,3);focus.transform.rotation=Quaternion.Euler(25,40,15);
     rig.driver.Update(output,fixture.rear.transform,.1f);
     var filteredReference=referenceFilter.Apply(new Pose(focus.transform.position,orbit.Heading),Time.deltaTime,orbit.SurfaceUp);
     var expected=orbit.DesiredPose(filteredReference);
     Assert.That(Vector3.Distance(output.position,expected.position),Is.LessThan(.001f));
     Assert.That(Quaternion.Angle(output.rotation,expected.rotation),Is.LessThan(.01f));
     fixture.controller.SetMode(CameraController.Mode.Driver);
     fixture.front.transform.SetPositionAndRotation(Vector3.one,Quaternion.Euler(5,30,0));
     rig.driver.Update(output,fixture.front.transform,0f);
     Assert.That(Vector3.Distance(output.position,fixture.front.transform.position),Is.LessThan(.001f));
    } finally {Object.DestroyImmediate(focus);}
   }
  }
  [Test] public void FollowAndPhysicsShareOneOrbitThroughTvAndCockpit() {
   using(var fixture=new CameraFixture()) {
    var focus=new GameObject("Shared orbit pivot");
    try {
     var config=focus.AddComponent<VPCameraTarget>();config.lookAtPoint=focus.transform;
     config.useCustomCameras=true;config.viewDistance=8f;config.viewHeight=1.6f;config.viewMinAngle=-90;
     var rig=fixture.controller.tvCameraSystem.GetComponent<VPCameraController>();var output=rig.transform;
     rig.driver.Initialize(output);rig.driver.SetTargetConfig(config);
     fixture.controller.SetMode(CameraController.Mode.SmoothFollow);rig.driver.Update(output,fixture.rear.transform,0f);
     var mode=(SharedOrbitCameraMode)rig.driver;
     mode.Orbit.Rotate(new Vector2(20,-5),-85,85);
     mode.Orbit.PanBy(new Vector3(.2f,.1f,.3f),Vector3.one*5);
     mode.Orbit.Zoom(1f,.06f,.5f,50f);
     rig.driver.Update(output,fixture.rear.transform,0f);
     var expected=mode.Orbit.DesiredPose(focus.transform.position);
     for(int cycle=0;cycle<3;cycle++) {
      fixture.controller.NextMode();Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.PhysicsRear));
      rig.driver.Reset(output,fixture.rear.transform);rig.driver.Update(output,fixture.rear.transform,0f);
      Assert.That(Vector3.Distance(output.position,expected.position),Is.LessThan(.001f));
      Assert.That(Quaternion.Angle(output.rotation,expected.rotation),Is.LessThan(.01f));
      Assert.That(fixture.rear.GetComponent<PhysicsCameraMode>().isActiveAndEnabled,Is.True);
      fixture.controller.NextMode();Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.Tv));
      rig.driver.OnDisable(output);output.position=Vector3.one*100;
      fixture.controller.NextMode();Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.Drone));
      fixture.controller.NextMode();rig.driver.OnEnable(output);rig.driver.Update(output,fixture.front.transform,0f);
      fixture.controller.NextMode();Assert.That(fixture.controller.CurrentMode,Is.EqualTo(CameraController.Mode.SmoothFollow));
      rig.driver.SetTargetConfig(config);rig.driver.Reset(output,fixture.rear.transform);rig.driver.Update(output,fixture.rear.transform,0f);
      Assert.That(Vector3.Distance(output.position,expected.position),Is.LessThan(.001f));
      Assert.That(Quaternion.Angle(output.rotation,expected.rotation),Is.LessThan(.01f));
      Assert.That(fixture.rear.GetComponent<PhysicsCameraMode>().isActiveAndEnabled,Is.False);
     }
    } finally {Object.DestroyImmediate(focus);}
   }
  }
  [Test] public void MenuBackdropAllowsOrbitPanAndZoomButControlsOwnTheirGestures() {
   using(var fixture=new CameraFixture()) {
    var focus=new GameObject("Menu orbit focus");
    var ui=new GameObject("Menu input surface",typeof(RectTransform),typeof(Canvas),typeof(UnityEngine.UI.GraphicRaycaster));
    var eventOwner=new GameObject("Menu input events",typeof(UnityEngine.EventSystems.EventSystem));
    var texture=new RenderTexture(640,480,24);
    try {
     var system=eventOwner.GetComponent<UnityEngine.EventSystems.EventSystem>();
     var callbacks=BindingFlags.Instance|BindingFlags.NonPublic;
     typeof(UnityEngine.EventSystems.EventSystem).GetMethod("OnEnable",callbacks).Invoke(system,null);
     typeof(UnityEngine.UI.GraphicRaycaster).GetMethod("OnEnable",callbacks).Invoke(ui.GetComponent<UnityEngine.UI.GraphicRaycaster>(),null);
     UnityEngine.EventSystems.EventSystem.current=system;
     var uiCamera=eventOwner.AddComponent<Camera>();uiCamera.targetTexture=texture;uiCamera.orthographic=true;uiCamera.cullingMask=1<<31;
     var canvas=ui.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=uiCamera;canvas.planeDistance=1;
     var background=new GameObject("Outside",typeof(RectTransform),typeof(UnityEngine.UI.Image),typeof(Perrinn424.UI.DrivingMenuBackdrop));
     var backRect=(RectTransform)background.transform;backRect.SetParent(ui.transform,false);backRect.anchorMin=Vector2.zero;backRect.anchorMax=Vector2.one;backRect.offsetMin=backRect.offsetMax=Vector2.zero;
     var panel=new GameObject("Menu control",typeof(RectTransform),typeof(UnityEngine.UI.Image));
     var panelRect=(RectTransform)panel.transform;panelRect.SetParent(ui.transform,false);panelRect.anchorMin=panelRect.anchorMax=new Vector2(.5f,.5f);panelRect.sizeDelta=new Vector2(100,100);
     foreach(var child in ui.GetComponentsInChildren<Transform>())child.gameObject.layer=31;
     texture.Create();Canvas.ForceUpdateCanvases();uiCamera.Render();
     var config=focus.AddComponent<VPCameraTarget>();config.lookAtPoint=focus.transform;config.viewDistance=8;config.viewHeight=1.6f;
     var rig=fixture.controller.tvCameraSystem.GetComponent<VPCameraController>();
     fixture.controller.SetMode(CameraController.Mode.SmoothFollow);rig.driver.SetTargetConfig(config);rig.driver.Update(rig.transform,fixture.rear.transform,0);
     rig.orbit.requireKeyPressed=true;rig.orbit.enablePanning=true;rig.orbit.panningBounds=Vector3.one*5;
     var mode=(SharedOrbitCameraMode)rig.driver;var flags=BindingFlags.Instance|BindingFlags.NonPublic;
     var over=typeof(SharedOrbitCameraMode).GetMethod("PointerOverControls",flags);
     var input=typeof(SharedOrbitCameraMode).GetMethod("ApplyPointer",flags);
     var position=RectTransformUtility.WorldToScreenPoint(uiCamera,panelRect.TransformPoint(panelRect.rect.center));
     Assert.That((bool)over.Invoke(mode,new object[]{position}),Is.True);
     Assert.That((bool)over.Invoke(mode,new object[]{Vector2.one}),Is.False,"Outside-click background must not block the camera");
     System.Action<Vector2,bool,bool,bool,float> step=(point,control,pan,rotate,scroll)=>input.Invoke(mode,new object[]{new Pose(Vector3.zero,Quaternion.identity),point,true,control,pan,rotate,scroll});
     float yaw=mode.Orbit.Yaw;
     step(new Vector2(10,10),false,false,true,0);step(new Vector2(40,10),false,false,true,0);
     Assert.That(mode.Orbit.Yaw,Is.GreaterThan(yaw));yaw=mode.Orbit.Yaw;
     step(new Vector2(60,10),true,false,true,0);Assert.That(mode.Orbit.Yaw,Is.GreaterThan(yaw),"An outside drag keeps ownership across the panel");
     step(Vector2.zero,false,false,false,0);yaw=mode.Orbit.Yaw;
     step(new Vector2(10,10),true,false,true,0);step(new Vector2(70,10),false,false,true,0);
     Assert.That(mode.Orbit.Yaw,Is.EqualTo(yaw),"A menu-origin press never becomes camera rotation on drag-out");
     step(Vector2.zero,false,false,false,0);var panBefore=mode.Orbit.Pan;
     step(new Vector2(10,10),false,true,false,0);step(new Vector2(30,20),false,true,false,0);Assert.That(mode.Orbit.Pan,Is.Not.EqualTo(panBefore));
     step(Vector2.zero,false,false,false,0);float distance=mode.Orbit.Distance;
     step(Vector2.zero,true,false,false,1);Assert.That(mode.Orbit.Distance,Is.EqualTo(distance),"Scrolling a menu must not zoom the camera");
     step(Vector2.zero,false,false,false,1);Assert.That(mode.Orbit.Distance,Is.LessThan(distance));
    } finally {
     var callbacks=BindingFlags.Instance|BindingFlags.NonPublic;
     typeof(UnityEngine.UI.GraphicRaycaster).GetMethod("OnDisable",callbacks).Invoke(ui.GetComponent<UnityEngine.UI.GraphicRaycaster>(),null);
     typeof(UnityEngine.EventSystems.EventSystem).GetMethod("OnDisable",callbacks).Invoke(eventOwner.GetComponent<UnityEngine.EventSystems.EventSystem>(),null);
     Object.DestroyImmediate(eventOwner);Object.DestroyImmediate(ui);Object.DestroyImmediate(focus);Object.DestroyImmediate(texture);
    }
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
    rear.AddComponent<PhysicsCameraMode>();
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
  [TestCase(false)] [TestCase(true)] public void PhysicsViewPreservesConfiguredForceVectors(bool forceVectors) {
   var host=new GameObject("Inactive physics force fixture");host.SetActive(false);
   var wheelHost=new GameObject("Inactive force wheel");wheelHost.SetActive(false);
   try {
    var wheel=wheelHost.AddComponent<VPKinematicWheelCollider>();
    wheel.gizmos.tireForce=forceVectors;wheel.gizmos.longLatTireForces=!forceVectors;
    wheel.gizmos.verticalLoad=forceVectors;
    var mode=host.AddComponent<PhysicsCameraMode>();mode.wheelsToShowGizmos=new[]{wheel,null,wheel};
    var flags=BindingFlags.Instance|BindingFlags.NonPublic;
    for(int cycle=0;cycle<2;cycle++) {
     typeof(PhysicsCameraMode).GetMethod("OnEnable",flags).Invoke(mode,null);
     Assert.That(wheel.alwaysShowGizmos,Is.True);
     Assert.That(wheel.gizmos.tireForce,Is.EqualTo(forceVectors));
     Assert.That(wheel.gizmos.longLatTireForces,Is.EqualTo(!forceVectors));
     Assert.That(wheel.gizmos.verticalLoad,Is.EqualTo(forceVectors));
     typeof(PhysicsCameraMode).GetMethod("OnDisable",flags).Invoke(mode,null);
     Assert.That(wheel.alwaysShowGizmos,Is.False);
     Assert.That(wheel.gizmos.tireForce,Is.EqualTo(forceVectors));
     Assert.That(wheel.gizmos.longLatTireForces,Is.EqualTo(!forceVectors));
     Assert.That(wheel.gizmos.verticalLoad,Is.EqualTo(forceVectors));
    }
   } finally {Object.DestroyImmediate(host);Object.DestroyImmediate(wheelHost);}
  }
  [Test] public void CameraSwitchRestoresAuthoredInactiveObjectsAndExistingWheelGizmos() {
   var host=new GameObject("Inactive physics lifecycle fixture");host.SetActive(false);
   var hidden=new GameObject("Originally hidden body");hidden.SetActive(false);
   var visible=new GameObject("Originally visible body");
   var wheelHost=new GameObject("Inactive configured wheel");wheelHost.SetActive(false);
   try {
    var wheel=wheelHost.AddComponent<VPKinematicWheelCollider>();wheel.alwaysShowGizmos=true;
    var mode=host.AddComponent<PhysicsCameraMode>();
    mode.disableGameObjects=new[]{hidden,visible,hidden,null};mode.wheelsToShowGizmos=new[]{wheel,wheel,null};
    var flags=BindingFlags.Instance|BindingFlags.NonPublic;
    for(int cycle=0;cycle<3;cycle++) {
     typeof(PhysicsCameraMode).GetMethod("OnEnable",flags).Invoke(mode,null);
     typeof(PhysicsCameraMode).GetMethod("OnEnable",flags).Invoke(mode,null);
     Assert.That(visible.activeSelf,Is.False);Assert.That(hidden.activeSelf,Is.False);
     typeof(PhysicsCameraMode).GetMethod("OnDisable",flags).Invoke(mode,null);
     typeof(PhysicsCameraMode).GetMethod("OnDisable",flags).Invoke(mode,null);
     Assert.That(visible.activeSelf,Is.True);Assert.That(hidden.activeSelf,Is.False);
     Assert.That(wheel.alwaysShowGizmos,Is.True);
    }
   } finally {Object.DestroyImmediate(host);Object.DestroyImmediate(hidden);Object.DestroyImmediate(visible);Object.DestroyImmediate(wheelHost);}
  }
  [Test] public void WheelOverlaysRenderOnlyForTheDrivingCameraAndReleaseCallbacksOnExit() {
   var host=new GameObject("Inactive overlay fixture");host.SetActive(false);
   var wheelHost=new GameObject("Inactive overlay wheel");wheelHost.SetActive(false);
   var main=new GameObject("Driving output").AddComponent<Camera>();main.enabled=false;
   var auxiliary=new GameObject("Mirror output").AddComponent<Camera>();auxiliary.enabled=false;
   var target=new RenderTexture(32,32,16);main.targetTexture=target;auxiliary.targetTexture=target;
   try {
    var wheel=wheelHost.AddComponent<VPKinematicWheelCollider>();
    var mode=host.AddComponent<PhysicsCameraMode>();mode.RenderCamera=main;mode.wheelsToShowGizmos=new[]{wheel};
    var flags=BindingFlags.Instance|BindingFlags.NonPublic;
    for(int cycle=0;cycle<3;cycle++) {
     typeof(PhysicsCameraMode).GetMethod("OnEnable",flags).Invoke(mode,null);
     auxiliary.Render();Assert.That(wheel.alwaysShowGizmos,Is.False);
     main.Render();Assert.That(wheel.alwaysShowGizmos,Is.True);
     auxiliary.Render();Assert.That(wheel.alwaysShowGizmos,Is.False);
     typeof(PhysicsCameraMode).GetMethod("OnDisable",flags).Invoke(mode,null);
     main.Render();Assert.That(wheel.alwaysShowGizmos,Is.False,"Leaving Physics must remove its camera callback");
    }
    LogAssert.NoUnexpectedReceived();
   } finally {
    Object.DestroyImmediate(host);Object.DestroyImmediate(wheelHost);
    Object.DestroyImmediate(main.gameObject);Object.DestroyImmediate(auxiliary.gameObject);Object.DestroyImmediate(target);
   }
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
