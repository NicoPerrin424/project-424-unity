using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Perrinn.Drive424;

public static class WheelCandidateReview
{
    public static void Run() {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity");
        var old=UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
        if(!Drive424RaceGrid.TryPose(old,1,out var position,out var rotation))throw new Exception("Grid unavailable");
        var car=old.gameObject;WheelCandidate.ApplyToSceneCar(car);car.transform.SetPositionAndRotation(position,rotation);
        foreach(var mb in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true))if(mb)mb.enabled=false;
        foreach(var c in UnityEngine.Object.FindObjectsOfType<Camera>(true))c.enabled=false;
        foreach(var rb in UnityEngine.Object.FindObjectsOfType<Rigidbody>(true))rb.isKinematic=true;
        foreach(var brand in car.GetComponentsInChildren<Perrinn424CadBranding>(true))brand.Initialize();
        var camera=new GameObject("Candidate review camera",typeof(Camera)).GetComponent<Camera>();camera.nearClipPlane=.02f;camera.farClipPlane=1500;camera.fieldOfView=40;camera.allowHDR=true;camera.allowMSAA=true;camera.clearFlags=CameraClearFlags.Skybox;
        var rt=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32) {antiAliasing=8};rt.Create();camera.targetTexture=rt;
        string output="Evidence/visual-review";Directory.CreateDirectory(output);
        var renderers=car.GetComponentsInChildren<Renderer>(true);var original=renderers.Select(r=>r.enabled).ToArray();
        foreach(string corner in new[]{"FL","FR","RL","RR"}) {
            float side=corner.EndsWith("R")?1:-1;float z=corner.StartsWith("R")?-3:0;
            foreach(bool inside in new[]{false,true}) {
                for(int i=0;i<renderers.Length;i++)renderers[i].enabled=original[i]&&(!inside||AnimationUtility.CalculateTransformPath(renderers[i].transform,car.transform).StartsWith("Meshes/Perrinn 424 V2/Wheel "+corner+"/",StringComparison.Ordinal));
                Vector3 target=new Vector3(side*.761f,.362f,z);
                Vector3 at=inside?new Vector3(side*.15f,.55f,z+.4f):new Vector3(side*1.7f,.6f,z+.55f);
                camera.transform.position=car.transform.TransformPoint(at);camera.transform.rotation=Quaternion.LookRotation(car.transform.TransformPoint(target)-camera.transform.position,Vector3.up);
                Physics.SyncTransforms();camera.Render();var prior=RenderTexture.active;RenderTexture.active=rt;
                var image=new Texture2D(1280,720,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1280,720),0,0);image.Apply();
                File.WriteAllBytes(Path.Combine(output,corner+"-"+(inside?"inside":"outside")+".png"),image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);RenderTexture.active=prior;
            }
        }
        camera.targetTexture=null;rt.Release();UnityEngine.Object.DestroyImmediate(rt);
        Debug.Log("WHEEL_CANDIDATE_REVIEW_RENDERED "+output);
    }
}
