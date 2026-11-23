using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VehiclePhysics;
namespace Perrinn.WheelUpdate20261123 {
public static class ProductionWheelGeometry {
 public const string Output="Assets/424 Setups/Review/PERRINN 424 wheel candidate.prefab";
 const string AssetFolder="Assets/424 3D Model/Wheels Onshape 2026";
 class Part {public string name,category;public int lod;}
 static string Key(string name,int lod){return name+"|"+lod;}
 static string MaterialPath(string name){return AssetFolder+"/"+name.Replace(' ','-')+".mat";}
    public static void ApplyToSceneCar(GameObject root) {
        var candidate=AssetDatabase.LoadAssetAtPath<GameObject>(Output);if(!candidate)throw new Exception("Candidate missing");
        var sources=candidate.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.StartsWith("CAD ")).GroupBy(f=>f.name).Select(g=>g.First()).ToArray();
        if(sources.Length!=14)throw new Exception("Expected two seven-part detail levels");
        var parts=new List<Part>();var meshes=new Dictionary<string,Mesh>();var materials=new Dictionary<string,Material>();
        foreach(var filter in sources){int at=filter.name.LastIndexOf(" LOD",StringComparison.Ordinal);string name=filter.name.Substring(4,at-4);int lod=int.Parse(filter.name.Substring(at+4));var part=new Part {name=name,lod=lod,category=name=="brake caliper"?"caliper":name=="wheel barrel"?"barrel":"rotating"};parts.Add(part);meshes[Key(name,lod)]=filter.sharedMesh;materials[MaterialPath(name)]=filter.GetComponent<MeshRenderer>().sharedMaterial;}
        var before=NonVisual(root);var anchors=Anchors(root);var tyres=Tyres(root);
        InstallGraphics(root,parts.ToArray(),meshes,materials);
        Equal(before,NonVisual(root),"Scene nonvisual contracts");Equal(anchors,Anchors(root),"Scene anchors");Equal(tyres,Tyres(root),"Scene tyres");
    }
    static void InstallGraphics(GameObject root,Part[] parts,Dictionary<string,Mesh> meshes,Dictionary<string,Material> materials) {
        var model=root.transform.Find("Meshes/Perrinn 424 V2");if(!model)throw new Exception("Legacy visual root missing");
        if(PrefabUtility.IsPartOfPrefabInstance(model.gameObject)){var instance=PrefabUtility.GetOutermostPrefabInstanceRoot(model.gameObject);if(!instance)throw new Exception("Inherited model instance missing");PrefabUtility.UnpackPrefabInstance(instance,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);}
        WheelDuctCleanup.Remove(root);
        foreach(string corner in new[]{"FL","FR","RL","RR"}) {
            var wheelRoot=model.Find("Wheel "+corner);var spin=wheelRoot.Find("Group_Tire "+corner);var hub=wheelRoot.Find("Group_Caliper "+corner);
            if(!spin||!hub)throw new Exception("Motion groups missing "+corner);
            var removed=wheelRoot.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.sharedMesh&&!f.name.Contains("Tire")&&!f.name.Contains("Duct")&&!f.name.Contains("Intake")&&!PathOf(f.transform,wheelRoot).Contains("Group_Suspension")).ToArray();
            if(removed.Length!=5)throw new Exception("Expected five legacy visual objects "+corner);
            foreach(var filter in removed){if(filter.transform.childCount!=0||filter.GetComponents<Component>().Any(c=>!(c is Transform)&&!(c is MeshFilter)&&!(c is MeshRenderer)))throw new Exception("Legacy visual has behavior/children");UnityEngine.Object.DestroyImmediate(filter.gameObject);}
            var renderers=new[]{new List<Renderer>(),new List<Renderer>()};var rotation=corner.EndsWith("R")?Quaternion.Euler(0,0,180):Quaternion.identity;
            foreach(var part in parts){var go=new GameObject("CAD "+part.name+" LOD"+part.lod,typeof(MeshFilter),typeof(MeshRenderer));go.layer=LayerMask.NameToLayer("Vehicles");go.transform.SetParent(Stationary(part)?hub:spin,false);go.transform.localRotation=rotation;go.transform.localScale=Vector3.one;go.GetComponent<MeshFilter>().sharedMesh=meshes[Key(part.name,part.lod)];var renderer=go.GetComponent<MeshRenderer>();renderer.sharedMaterial=materials[MaterialPath(part.name)];renderers[part.lod].Add(renderer);}
            var groupObject=new GameObject("CAD wheel detail");groupObject.transform.SetParent(wheelRoot,false);var group=groupObject.AddComponent<LODGroup>();group.fadeMode=LODFadeMode.None;group.SetLODs(new[]{new LOD(.16f,renderers[0].ToArray()),new LOD(0,renderers[1].ToArray())});group.localReferencePoint=spin.localPosition;group.size=.5f;
        }
    }
    static bool Stationary(Part p){return p.category=="caliper"||p.category=="barrel";}
    static string PathOf(Transform t,Transform root) {return AnimationUtility.CalculateTransformPath(t,root);}
    static Dictionary<string,string> NonVisual(GameObject root) {
        var d=new Dictionary<string,string>();foreach(var c in root.GetComponentsInChildren<Component>(true)) {
            if(!c)throw new Exception("Missing script in source vehicle");
            if(c is Transform||c is Renderer||c is MeshFilter||c is LODGroup)continue;
            d.Add(PathOf(c.transform,root.transform)+"|"+c.GetType().FullName+"|"+Array.IndexOf(c.GetComponents(c.GetType()),c),EditorJsonUtility.ToJson(c));
        }return d;
    }
    static Dictionary<string,string> Anchors(GameObject root) {
        var d=new Dictionary<string,string>();foreach(var w in root.GetComponentsInChildren<VPKinematicWheelCollider>(true)) {
            w.GetVisualTransforms(out var spin,out var hub,out var suspension);
            foreach(var t in new[]{w.transform,spin,hub,suspension})if(t){string path=PathOf(t,root.transform);d[path]=JsonUtility.ToJson(new Pose(t.localPosition,t.localRotation))+"|"+t.localScale+"|"+PathOf(t.parent,root.transform);}
        }return d;
    }
    static Dictionary<string,string> Tyres(GameObject root) {
        var d=new Dictionary<string,string>();foreach(var f in root.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.EndsWith("_Tire",StringComparison.Ordinal))) {
            var r=f.GetComponent<MeshRenderer>();d[PathOf(f.transform,root.transform)]=f.sharedMesh.GetInstanceID()+"|"+string.Join(",",r.sharedMaterials.Select(m=>m.GetInstanceID()))+"|"+JsonUtility.ToJson(new Pose(f.transform.localPosition,f.transform.localRotation))+"|"+JsonUtility.ToJson(f.transform.localScale);
        }if(d.Count!=4)throw new Exception("Expected four source tyres");return d;
    }
    static void Equal(Dictionary<string,string> a,Dictionary<string,string> b,string label) {
        if(a.Count!=b.Count)throw new Exception(label+": count changed");
        foreach(var pair in a)if(!b.TryGetValue(pair.Key,out var v)||v!=pair.Value)throw new Exception(label+": changed "+pair.Key);
    }
}
}
