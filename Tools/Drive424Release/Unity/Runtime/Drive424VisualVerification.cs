using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VehiclePhysics;
using Perrinn424.CameraSystem;
namespace Perrinn.Drive424 {
 public static class Drive424VisualVerification {
  public static IEnumerator Run(string output) {
   Directory.CreateDirectory(output);var errors=new List<string>();
   Application.LogCallback handler=(message,trace,type)=>{if((type==LogType.Exception||type==LogType.Error)&&errors.Count<16)errors.Add(message);};
   Application.logMessageReceived+=handler;
   try {
    var controller=UnityEngine.Object.FindObjectOfType<CameraController>();
    if(!controller)throw new InvalidOperationException("No driving camera controller.");
    float lightingDeadline=Time.realtimeSinceStartup+5;
    for(int frame=0;frame<120&&Time.realtimeSinceStartup<lightingDeadline;frame++) {
     var probe=new Color[1];RenderSettings.ambientProbe.Evaluate(new[]{Vector3.up},probe);
     if(probe[0].maxColorComponent>0.001f)break;
     yield return null;
    }
    var label=UnityEngine.Object.FindObjectOfType<Drive424DriverLabel>();
    var observations=new List<string>();
    var modes=label?new[]{CameraController.Mode.Driver,CameraController.Mode.SmoothFollow,CameraController.Mode.Orbit,CameraController.Mode.OrbitFixed,CameraController.Mode.Tv,CameraController.Mode.PhysicsFront,CameraController.Mode.PhysicsRear,CameraController.Mode.Driver}:new[]{CameraController.Mode.Driver,CameraController.Mode.PhysicsFront,CameraController.Mode.PhysicsRear,CameraController.Mode.Driver};
    foreach(var mode in modes) {
     controller.SetMode(mode);yield return new WaitForSecondsRealtime(.2f);yield return new WaitForEndOfFrame();
     if(label) {
      observations.Add(mode+":PhysicalNames="+label.NameRenderers.Length);
      if(label.NameRenderers.Length!=3)throw new InvalidOperationException("The car must carry two side names and one rear bodywork name.");
     }
     var cameras=UnityEngine.Object.FindObjectsOfType<PhysicsCameraMode>().Where(camera=>camera.isActiveAndEnabled).ToArray();
     if(mode==CameraController.Mode.PhysicsFront||mode==CameraController.Mode.PhysicsRear) {
      if(cameras.Length!=1||cameras.Any(camera=>camera.wheelsToShowGizmos.Where(wheel=>wheel).Any(wheel=>!wheel.alwaysShowGizmos)))throw new InvalidOperationException("Physics camera did not enable wheel visuals.");
     }
     ScreenCapture.CaptureScreenshot(Path.Combine(output,mode+".png"));yield return null;yield return null;
    }
    var values=new Color[3];RenderSettings.ambientProbe.Evaluate(new[]{Vector3.up,Vector3.forward,Vector3.right},values);
    File.WriteAllLines(Path.Combine(output,"visual-report.txt"),new[]{"FullScreen="+Screen.fullScreen,"Mode="+Screen.fullScreenMode,"Size="+Screen.width+"x"+Screen.height,"Errors="+errors.Count,"Ambient="+string.Join(";",values.Select(c=>c.ToString()))}.Concat(observations).Concat(errors));
    if(errors.Count>0)throw new InvalidOperationException("Camera switching produced errors.");
   } finally {Application.logMessageReceived-=handler;}
  }
 }
}
