using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Perrinn424;
using Perrinn424.EditorTools;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public class Perrinn424VisibilityTests
{
    [TestCase(0)] [TestCase(1)]
    public void RearGlassFollowsOriginalCadCurveWhileRaisedSillAndFrontRemain(int lod)
    {
        var mesh=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/424 3D Model/Car Onshape 2026/Body Panels/Glass LOD"+lod+".asset");
        var points=SidePanes(mesh).Select(p=>new Vector2(p.z,p.y)).Distinct().ToList();
        Assert.That(points.Min(p=>p.y),Is.EqualTo(.679910779f).Within(.000002f));
        var hull=Hull(points);
        float[] levels={.71f,.75f,.78f,.81f,.83f};
        float[] rear={1.275024804f,1.307071431f,1.312145062f,1.301464836f,1.278980139f};
        float[] front={.866688512f,.858165678f,.869970474f,.887540157f,.910198396f};
        for(int i=0;i<levels.Length;i++) {
            var slice=Slice(hull,levels[i]);
            Assert.That(slice.Max(),Is.EqualTo(rear[i]).Within(lod==0?.0003f:.0015f),"Old CAD rear edge at height "+levels[i]);
            Assert.That(slice.Min(),Is.EqualTo(front[i]).Within(lod==0?.0003f:.0015f),"Retained current front edge at height "+levels[i]);
        }
    }

    [Test]
    public void WideFeedFitsExistingHudAndRetainsCameraPose()
    {
        var car=PrefabUtility.LoadPrefabContents(Perrinn424HudSetup.CarPath);
        try {
            Perrinn424HudSetup.Check(car);
            var mount=car.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Rear-View Camera");
            Assert.That(Vector3.Distance(mount.localPosition,new Vector3(0,1.11f,-1.51f)),Is.LessThan(.000001f));
            Assert.That(Quaternion.Angle(mount.localRotation,Quaternion.Euler(10,180,0)),Is.LessThan(.001f));
            var camera=car.GetComponentsInChildren<Camera>(true).Single(c=>c.name=="Onboard Camera");
            Assert.That(camera.fieldOfView,Is.EqualTo(30));
            Assert.That(camera.aspect,Is.EqualTo(5).Within(.001f));
            var hud=car.GetComponentInChildren<OnboardHudDisplay>(true);
            var before=new Dictionary<Text,string>();
            foreach(var text in new[]{hud.throttle,hud.brake,hud.batteryTemperature,hud.framesPerSecond,hud.referenceLap,hud.recordedDate,hud.idealLap})before[text]=text.text;
            hud.throttle.text="100";hud.brake.text="100";hud.batteryTemperature.text="-125.5";
            hud.framesPerSecond.text="999";hud.referenceLap.text="59:59.999";hud.recordedDate.text="2026-11-25";hud.idealLap.text="59:59.999";
            Canvas.ForceUpdateCanvases();
            foreach(var text in hud.GetComponentsInChildren<Text>(true))Assert.That(text.preferredWidth,Is.LessThanOrEqualTo(text.rectTransform.rect.width+.5f),text.name);
            foreach(var pair in before)pair.Key.text=pair.Value;
        } finally {PrefabUtility.UnloadPrefabContents(car);}
    }

    [Test]
    public void OtherDisplaysOfTheSharedFeedRetainItsAspect()
    {
        var overlay=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Features/UI Design/Content/Onboard Cameras.prefab");
        Assert.That(overlay.GetComponent<AspectRatioFitter>().aspectRatio,Is.EqualTo(5));
        var legacy=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Features/Utilities/Runtime/Camera/Content/Rear-View Camera Canvas.prefab");
        var image=legacy.GetComponentInChildren<RawImage>(true).rectTransform;
        Assert.That(image.sizeDelta.x/image.sizeDelta.y,Is.EqualTo(5));
    }

    // The glass asset also contains the windscreen and small legacy surfaces hidden
    // by the opaque surrounds. Measure the two main connected side panes.
    static IEnumerable<Vector3> SidePanes(Mesh mesh)
    {
        var vertices=mesh.vertices;var parent=Enumerable.Range(0,vertices.Length).ToArray();
        var welded=new Dictionary<Vector3Int,int>();
        Func<int,int> find=null;find=i=>{while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}return i;};
        Action<int,int> join=(a,b)=>parent[find(a)]=find(b);
        for(int i=0;i<vertices.Length;i++) {
            var p=vertices[i];var key=new Vector3Int(Mathf.RoundToInt(p.x*1000000),Mathf.RoundToInt(p.y*1000000),Mathf.RoundToInt(p.z*1000000));
            if(welded.TryGetValue(key,out int previous))join(i,previous);else welded[key]=i;
        }
        var triangles=mesh.triangles;
        for(int i=0;i<triangles.Length;i+=3){join(triangles[i],triangles[i+1]);join(triangles[i],triangles[i+2]);}
        var groups=Enumerable.Range(0,vertices.Length).GroupBy(i=>find(i)).Select(g=>g.Select(i=>vertices[i]).ToList()).ToArray();
        return new[]{-1,1}.SelectMany(side=>groups.Where(g=>g.All(p=>p.x*side>.30f)).OrderByDescending(g=>g.Count).First());
    }

    static List<Vector2> Hull(List<Vector2> points)
    {
        points=points.OrderBy(p=>p.x).ThenBy(p=>p.y).ToList();var result=new List<Vector2>();
        foreach(var row in new[]{points,points.AsEnumerable().Reverse().ToList()}) {
            var half=new List<Vector2>();foreach(var p in row){while(half.Count>1 && Cross(half[half.Count-1]-half[half.Count-2],p-half[half.Count-1])<=0)half.RemoveAt(half.Count-1);half.Add(p);}
            half.RemoveAt(half.Count-1);result.AddRange(half);
        }
        return result;
    }
    static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
    static List<float> Slice(List<Vector2> hull,float height)
    {
        var hits=new List<float>();for(int i=0;i<hull.Count;i++){var a=hull[i];var b=hull[(i+1)%hull.Count];if(Mathf.Abs(b.y-a.y)<1e-9f)continue;float t=(height-a.y)/(b.y-a.y);if(t>=0 && t<=1)hits.Add(Mathf.Lerp(a.x,b.x,t));}return hits;
    }
}
