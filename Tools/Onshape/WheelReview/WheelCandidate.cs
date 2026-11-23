using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VehiclePhysics;

public static class WheelCandidate
{
    public const string AssetFolder="Assets/424 3D Model/Wheels Onshape 2026";
    public const string NordOutput="Assets/424 Setups/Review/PERRINN 424 Nordschleife wheel candidate.prefab";
    public const string Output="Assets/424 Setups/Review/PERRINN 424 wheel candidate.prefab";
    public const string ShaderName="Standard";
    public const string OriginalRimMaterial="Assets/424 3D Model/Car V2/Materials/424_Rim.mat";
    public const string SteelShaderName="Standard";
    [Serializable] class Part {public string name,category;public int lod;public bool reuseBase;public float[] vertices,normals,uv;public int[] triangles;}
    [Serializable] class Parts {public Part[] parts;}
    [Serializable] class Installed {public string part,mesh,material,motion;public int lod,triangles,vertices;public bool readable;}
    [Serializable] class Report {
        public string source="99e7113f465b13b627658f5b",prefab=Output;
        public string note="Review only. Closed, UV-mapped rim with original Standard finish and exterior lighting; distance LOD on CAD parts only. Original tyre and physics/animation contracts retained; six obsolete wheel duct/intake visuals removed. Machined hub and blackened nut use finish B. GPU-optimized, non-readable meshes; texture-free Standard lighting shader retains lights/shadows/reflections.";
        public int corners,sourceFrontTriangles=50380,sourceRearTriangles=48678;
        public int[] candidateTrianglesPerCorner=new int[2];
        public List<Installed> parts=new List<Installed>();
        public List<string> checks=new List<string>();
    }
    public static void Create(){Build(false);}
    public static void Optimize(){Build(true);}
    static string Key(string name,int lod){return name+"|"+lod;}
    static string MeshPath(string name,int lod){return AssetFolder+"/"+name.Replace(' ','-')+(lod==0?"":"-lod1")+".asset";}
    static string MaterialPath(string name){return AssetFolder+"/"+name.Replace(' ','-')+".mat";}
    static void Build(bool replace) {
        if(!File.Exists(".drive424-build-copy"))throw new Exception("Use a marked disposable project; never modify production through this utility");
        string[] args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-wheelParts");
        if(i<0||i+1>=args.Length)throw new Exception("Specify -wheelParts /absolute/path/to/mesh-input.json");
        var payload=JsonUtility.FromJson<Parts>(File.ReadAllText(args[i+1]));
        if(payload.parts.Length!=14||payload.parts.GroupBy(p=>p.name).Count()!=7||payload.parts.Any(p=>p.category=="upright")||payload.parts.Any(p=>p.lod<0||p.lod>1))throw new Exception("Expected seven approved parts at two detail levels");
        Directory.CreateDirectory(AssetFolder);Directory.CreateDirectory(Path.GetDirectoryName(Output));AssetDatabase.Refresh();
        var shader=Shader.Find(ShaderName);if(!shader||ShaderUtil.ShaderHasError(shader))throw new Exception("Wheel metal shader missing or invalid");
        var meshes=new Dictionary<string,Mesh>();var materials=new Dictionary<string,Material>();var report=new Report();
        foreach(var p in payload.parts.OrderBy(p=>p.lod)) {
            string path=MeshPath(p.name,p.lod),matPath=MaterialPath(p.name);
            Mesh mesh;
            if(p.reuseBase){mesh=meshes[Key(p.name,0)];path=MeshPath(p.name,0);}
            else {
                if(p.vertices.Length%3!=0||p.normals.Length!=p.vertices.Length||p.triangles.Length%3!=0)throw new Exception("Malformed mesh "+p.name);
                var fresh=new Mesh {name="424 common "+p.name+" LOD"+p.lod,indexFormat=p.vertices.Length/3>65535?IndexFormat.UInt32:IndexFormat.UInt16};
                fresh.vertices=Vectors(p.vertices);fresh.normals=Vectors(p.normals);fresh.triangles=p.triangles;if(p.uv!=null&&p.uv.Length>0){if(p.uv.Length!=fresh.vertexCount*2)throw new Exception("Invalid rim UV mapping");fresh.uv=Enumerable.Range(0,p.uv.Length/2).Select(n=>new Vector2(p.uv[n*2],p.uv[n*2+1])).ToArray();fresh.RecalculateTangents();}fresh.RecalculateBounds();
                fresh.OptimizeIndexBuffers();fresh.OptimizeReorderVertexBuffer();
                mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(mesh){if(!replace)throw new Exception("Preserve existing candidate before regeneration");EditorUtility.CopySerialized(fresh,mesh);UnityEngine.Object.DestroyImmediate(fresh);}
                else{mesh=fresh;AssetDatabase.CreateAsset(mesh,path);}
                var serialized=new SerializedObject(mesh);var readable=serialized.FindProperty("m_IsReadable");if(readable==null)throw new Exception("Mesh readability field unavailable");readable.boolValue=false;serialized.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(mesh);
            }
            meshes[Key(p.name,p.lod)]=mesh;
            if(!materials.ContainsKey(matPath)) {
                var fresh=Material(p.name,shader);var mat=AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if(mat){if(!replace)throw new Exception("Preserve existing material before regeneration");EditorUtility.CopySerialized(fresh,mat);UnityEngine.Object.DestroyImmediate(fresh);EditorUtility.SetDirty(mat);}
                else{mat=fresh;AssetDatabase.CreateAsset(mat,matPath);}
                materials[matPath]=mat;
            }
            report.parts.Add(new Installed {part=p.name,lod=p.lod,mesh=path,material=matPath,motion=Stationary(p)?"wheel hub / steering":"wheel spin",triangles=(int)mesh.GetIndexCount(0)/3,vertices=mesh.vertexCount,readable=mesh.isReadable});
            report.candidateTrianglesPerCorner[p.lod]+=(int)mesh.GetIndexCount(0)/3;
        }
        AssetDatabase.SaveAssets();
        foreach(var pair in new[]{new[]{"Assets/424 Setups/PERRINN 424 base.prefab",Output},new[]{"Assets/424 Setups/PERRINN 424 Nordschleife.prefab",NordOutput}}) {
            var root=PrefabUtility.LoadPrefabContents(pair[0]);
            try {
                var before=NonVisual(root);var anchors=Anchors(root);var tyres=Tyres(root);
                InstallGraphics(root,payload.parts,meshes,materials);
                Equal(before,NonVisual(root),"Nonvisual component contracts");Equal(anchors,Anchors(root),"Wheel anchors");Equal(tyres,Tyres(root),"Tyres");
                if(root.GetComponentsInChildren<MeshFilter>(true).Count(f=>f.name.StartsWith("CAD "))!=56)throw new Exception("Expected two seven-part detail levels at four corners");
                PrefabUtility.SaveAsPrefabAsset(root,pair[1]);report.corners+=4;report.checks.Add(pair[1]+": tyre, nonvisual settings and motion anchors unchanged");
            }finally{PrefabUtility.UnloadPrefabContents(root);}
        }
        // The initial shared steel material is superseded by separate hub and nut finishes.
        if(replace)foreach(string legacy in new[]{"steel.mat"})AssetDatabase.DeleteAsset(AssetFolder+"/"+legacy);
        AssetDatabase.SaveAssets();for(int level=0;level<2;level++)report.candidateTrianglesPerCorner[level]+=9792;
        File.WriteAllText("Evidence/wheel-candidate-install-v2.json",JsonUtility.ToJson(report,true));
        Debug.Log("WHEEL_CANDIDATE_OPTIMIZED "+Output+" triangles/tyre "+string.Join(",",report.candidateTrianglesPerCorner));
    }
    public static void ApplyToSceneCar(GameObject root) {
        if(!File.Exists(".drive424-build-copy"))throw new Exception("Scene changes require a marked disposable project");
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
            foreach(var part in parts){var go=new GameObject("CAD "+part.name+" LOD"+part.lod,typeof(MeshFilter),typeof(MeshRenderer));go.layer=LayerMask.NameToLayer("Vehicles");go.transform.SetParent(Stationary(part)?hub:spin,false);go.transform.localRotation=rotation;go.transform.localScale=Vector3.one;go.GetComponent<MeshFilter>().sharedMesh=meshes[Key(part.name,part.lod)];var renderer=go.GetComponent<MeshRenderer>();renderer.reflectionProbeUsage=ReflectionProbeUsage.Simple;renderer.sharedMaterial=materials[MaterialPath(part.name)];renderer.lightProbeUsage=LightProbeUsage.BlendProbes;renderer.probeAnchor=root.transform.Find("Meshes/Reflection Probe Ext");if(!renderer.probeAnchor)throw new Exception("Original exterior probe anchor missing");renderers[part.lod].Add(renderer);}
            var groupObject=new GameObject("CAD wheel detail");groupObject.transform.SetParent(wheelRoot,false);var group=groupObject.AddComponent<LODGroup>();group.fadeMode=LODFadeMode.None;group.SetLODs(new[]{new LOD(.16f,renderers[0].ToArray()),new LOD(0,renderers[1].ToArray())});group.localReferencePoint=spin.localPosition;group.size=.5f;
        }
    }
    static bool Stationary(Part p){return p.category=="caliper"||p.category=="barrel";}
    static Vector3[] Vectors(float[] f){var v=new Vector3[f.Length/3];for(int i=0;i<v.Length;i++)v[i]=new Vector3(f[i*3],f[i*3+1],f[i*3+2]);return v;}
    public static Material OriginalRimFinish(){
        var source=AssetDatabase.LoadAssetAtPath<Material>(OriginalRimMaterial);if(!source)throw new Exception("Original rim material missing");
        var mat=new Material(source){name="rim"};mat.SetTexture("_BumpMap",null);mat.DisableKeyword("_NORMALMAP");mat.SetTexture("_OcclusionMap",null);return mat;
    }
    static Material Material(string part,Shader shader) {
        if(part=="rim")return OriginalRimFinish();
        if(part=="wheel hub"||part=="wheel nut"){shader=Shader.Find(SteelShaderName);if(!shader||ShaderUtil.ShaderHasError(shader))throw new Exception("Machined steel shader missing or invalid");}
        var mat=new Material(shader){name=(part=="wheel hub"||part=="wheel nut")?"424 machined steel":"424 common "+part,enableInstancing=true};Color color;float metallic=.65f,smooth=.5f;
        switch(part){case "rim":color=new Color(.5f,.51f,.52f);metallic=.12f;smooth=.35f;break;case "brake caliper":color=new Color(.45f,.015f,.01f);metallic=.2f;break;case "wheel barrel":color=new Color(.18f,.19f,.20f);metallic=.25f;smooth=.35f;break;case "brake disc":color=new Color(.18f,.17f,.13f);smooth=.4f;break;case "wheel hub":color=new Color(.31f,.32f,.33f);metallic=.9f;smooth=.5f;break;case "wheel nut":color=new Color(.12f,.125f,.13f);metallic=.9f;smooth=.38f;break;default:color=new Color(.25f,.2f,.08f);break;}
        mat.SetOverrideTag("RenderType","Opaque");mat.SetFloat("_Mode",0);mat.SetInt("_SrcBlend",1);mat.SetInt("_DstBlend",0);mat.SetInt("_ZWrite",1);mat.renderQueue=2000;
        mat.color=color;mat.SetFloat("_Metallic",metallic);mat.SetFloat("_Glossiness",smooth);return mat;
    }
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
