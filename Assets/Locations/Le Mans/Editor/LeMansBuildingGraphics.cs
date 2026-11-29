using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Perrinn424.EditorTools
{
// Lossless opaque partition of the fixed mixed-material buildings model.
public static class LeMansBuildingGraphics
{
    public const string ChunkRoot="Le Mans spatial chunks";
    public const string RootFolder="Assets/Locations/Le Mans/Spatial Graphics";
    public const string DrivingScene="Assets/Scenes/424 Le Mans Scene.unity";
    public const string LocationScene="Assets/Locations/Le Mans/Le Mans Location Scene.unity";
    [Serializable] public class Summary {
        public float cellSize; public int sources,chunks,originalVertices,partitionVertices;
        public long originalTriangles,partitionTriangles; public int retainedRenderers;
    }
    [MenuItem("PERRINN 424/Circuits/Le Mans/Optimize building graphics")]
    public static void ApplySavedScenes() {
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Exit Play Mode first.");
        if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        foreach(string path in new[]{DrivingScene,LocationScene}) {
            var scene=EditorSceneManager.OpenScene(path);
            var root=GameObject.Find("Le Mans Environment");if(!root)throw new InvalidOperationException("Le Mans environment missing.");
            ApplyToEnvironment(root);EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
        }
    }
    // The two authored scenes own separate generated assets, so rebuilding either
    // cannot invalidate the other scene's mesh references.
    public static Summary ApplyToEnvironment(GameObject graphics) {
        if(!graphics||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("A saved Le Mans authoring scene is required.");
        string context=graphics.scene.path==DrivingScene?"Driving":graphics.scene.path==LocationScene?"Location":null;
        if(context==null)throw new InvalidOperationException("Unsupported Le Mans authoring scene.");
        var sourceFilters=graphics.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name=="default"&&f.sharedMesh&&AssetDatabase.GetAssetPath(f.sharedMesh).EndsWith("/buildings.obj")).ToArray();
        if(sourceFilters.Length!=1)throw new InvalidOperationException("Expected the single original Le Mans buildings mesh.");
        const float cellSize=400;
        string meshFolder=RootFolder+"/"+context;
        Restore(graphics);
        if(AssetDatabase.IsValidFolder(meshFolder))AssetDatabase.DeleteAsset(meshFolder);
        if(!AssetDatabase.IsValidFolder(RootFolder))AssetDatabase.CreateFolder("Assets/Locations/Le Mans","Spatial Graphics");
        AssetDatabase.CreateFolder(RootFolder,context);
        var summary=new Summary {cellSize=cellSize};
        Mesh assetRoot=null;int assetVertices=0,assetPart=0;
        var sources=graphics.GetComponentsInChildren<MeshFilter>(true);
        foreach(var filter in sources) {
            var renderer=filter.GetComponent<MeshRenderer>();var mesh=filter.sharedMesh;
            if(!renderer||!renderer.enabled||!renderer.gameObject.activeInHierarchy||!mesh)continue;
            if(renderer.GetComponentInParent<LODGroup>()||renderer.GetComponentInParent<Rigidbody>())continue;
            {
                if(renderer.name!="default"||!AssetDatabase.GetAssetPath(mesh).EndsWith("/buildings.obj")||
                    (GameObjectUtility.GetStaticEditorFlags(renderer.gameObject)&StaticEditorFlags.OccludeeStatic)==0)continue;
            }
            var splitSlots=renderer.sharedMaterials.Select(m=>m&&m.renderQueue<3000&&m.GetTag("DisableBatching",false,"False")=="False").ToArray();
            if(splitSlots.Length!=mesh.subMeshCount||!splitSlots.Any(v=>v))continue;
            var retainedSlots=new List<int>[mesh.subMeshCount];
            if(Mathf.Max(renderer.bounds.size.x,renderer.bounds.size.z)<=cellSize)continue;
            if(mesh.blendShapeCount!=0||mesh.bindposes.Length!=0)throw new InvalidOperationException("Expected unskinned static track mesh: "+filter.name);
            var vertices=mesh.vertices;
            var groups=new Dictionary<Vector2Int,List<int>[]>();
            long sourceTriangles=0;
            for(int s=0;s<mesh.subMeshCount;s++) {
                if(mesh.GetTopology(s)!=MeshTopology.Triangles)throw new InvalidOperationException("Non-triangle mesh: "+filter.name);
                int[] indices=mesh.GetIndices(s);sourceTriangles+=indices.Length/3;
                if(summary.originalTriangles+sourceTriangles>3000000)throw new InvalidOperationException("Le Mans partition triangle budget exceeded.");
                if(!splitSlots[s]) {retainedSlots[s]=indices.ToList();continue;}
                for(int i=0;i<indices.Length;i+=3) {
                    Vector3 center=filter.transform.TransformPoint((vertices[indices[i]]+vertices[indices[i+1]]+vertices[indices[i+2]])/3);
                    var key=new Vector2Int(Mathf.FloorToInt(center.x/cellSize),Mathf.FloorToInt(center.z/cellSize));
                    if(!groups.TryGetValue(key,out var slots)) {
                        if(groups.Count>=4096||summary.chunks+groups.Count>=20000)throw new InvalidOperationException("Le Mans partition chunk budget exceeded.");
                        slots=new List<int>[mesh.subMeshCount];groups.Add(key,slots);
                    }
                    if(slots[s]==null)slots[s]=new List<int>();
                    slots[s].Add(indices[i]);slots[s].Add(indices[i+1]);slots[s].Add(indices[i+2]);
                }
            }
            if(groups.Count<=1)continue;
            var normals=mesh.normals;var tangents=mesh.tangents;var colors=mesh.colors;
            var uv=new List<Vector4>[8];var dimensions=new int[8];
            for(int channel=0;channel<8;channel++) {
                var attribute=(VertexAttribute)((int)VertexAttribute.TexCoord0+channel);
                if(!mesh.HasVertexAttribute(attribute))continue;
                dimensions[channel]=mesh.GetVertexAttributeDimension(attribute);
                uv[channel]=new List<Vector4>();mesh.GetUVs(channel,uv[channel]);
            }
            var parent=new GameObject(ChunkRoot).transform;parent.SetParent(filter.transform,false);
            foreach(var group in groups.OrderBy(p=>p.Key.x).ThenBy(p=>p.Key.y)) {
                int[] originals=group.Value.Where(v=>v!=null).SelectMany(v=>v).Distinct().ToArray();
                var remap=new Dictionary<int,int>(originals.Length);
                for(int i=0;i<originals.Length;i++)remap.Add(originals[i],i);
                var chunk=new Mesh {name=filter.name+"_"+group.Key.x+"_"+group.Key.y,
                    indexFormat=originals.Length>65535?IndexFormat.UInt32:IndexFormat.UInt16};
                chunk.vertices=originals.Select(i=>vertices[i]).ToArray();
                if(normals.Length!=0)chunk.normals=originals.Select(i=>normals[i]).ToArray();
                if(tangents.Length!=0)chunk.tangents=originals.Select(i=>tangents[i]).ToArray();
                if(colors.Length!=0)chunk.colors=originals.Select(i=>colors[i]).ToArray();
                for(int channel=0;channel<8;channel++)if(uv[channel]!=null) {
                    int c=channel;
                    if(dimensions[c]==2)chunk.SetUVs(c,originals.Select(i=>(Vector2)uv[c][i]).ToList());
                    else if(dimensions[c]==3)chunk.SetUVs(c,originals.Select(i=>(Vector3)uv[c][i]).ToList());
                    else chunk.SetUVs(c,originals.Select(i=>uv[c][i]).ToList());
                }
                var materials=new List<Material>();int submesh=0;
                chunk.subMeshCount=group.Value.Count(v=>v!=null);
                for(int s=0;s<group.Value.Length;s++)if(group.Value[s]!=null) {
                    chunk.SetTriangles(group.Value[s].Select(i=>remap[i]).ToArray(),submesh++);
                    materials.Add(renderer.sharedMaterials[s]);summary.partitionTriangles+=group.Value[s].Count/3;
                }
                chunk.RecalculateBounds();
                // Keep generated output in bounded ordinary-Git assets, preserving each chunk.
                if(!assetRoot||assetVertices+chunk.vertexCount>150000) {
                    if(assetPart>=64)throw new InvalidOperationException("Le Mans generated-asset budget exceeded.");
                    string assetPath=meshFolder+"/lemans-spatial-"+(assetPart++).ToString("00")+".asset";
                    AssetDatabase.CreateAsset(chunk,assetPath);assetRoot=chunk;assetVertices=0;
                } else AssetDatabase.AddObjectToAsset(chunk,assetRoot);
                assetVertices+=chunk.vertexCount;
                var go=new GameObject(chunk.name,typeof(MeshFilter),typeof(MeshRenderer));
                go.layer=filter.gameObject.layer;go.transform.SetParent(parent,false);
                go.GetComponent<MeshFilter>().sharedMesh=chunk;
                var target=go.GetComponent<MeshRenderer>();EditorUtility.CopySerialized(renderer,target);
                target.sharedMaterials=materials.ToArray();
                GameObjectUtility.SetStaticEditorFlags(go,GameObjectUtility.GetStaticEditorFlags(filter.gameObject));
                if(LeMansGraphicsOptimisation.CanBatch(target,graphics.transform))
                    GameObjectUtility.SetStaticEditorFlags(go,GameObjectUtility.GetStaticEditorFlags(go)|StaticEditorFlags.BatchingStatic);
                summary.chunks++;summary.partitionVertices+=originals.Length;
            }
            if(retainedSlots.Any(v=>v!=null)) {
                int[] kept=retainedSlots.Where(v=>v!=null).SelectMany(v=>v).Distinct().ToArray();
                var remap=kept.Select((index,mapped)=>(index,mapped)).ToDictionary(pair=>pair.index,pair=>pair.mapped);
                var retained=new Mesh {name=filter.name+"_retained",indexFormat=kept.Length>65535?IndexFormat.UInt32:IndexFormat.UInt16};
                retained.vertices=kept.Select(i=>vertices[i]).ToArray();
                if(normals.Length>0)retained.normals=kept.Select(i=>normals[i]).ToArray();
                if(tangents.Length>0)retained.tangents=kept.Select(i=>tangents[i]).ToArray();
                if(colors.Length>0)retained.colors=kept.Select(i=>colors[i]).ToArray();
                for(int channel=0;channel<8;channel++)if(uv[channel]!=null) {
                    int c=channel;
                    if(dimensions[c]==2)retained.SetUVs(c,kept.Select(i=>(Vector2)uv[c][i]).ToList());
                    else if(dimensions[c]==3)retained.SetUVs(c,kept.Select(i=>(Vector3)uv[c][i]).ToList());
                    else retained.SetUVs(c,kept.Select(i=>uv[c][i]).ToList());
                }
                var keptMaterials=new List<Material>();retained.subMeshCount=retainedSlots.Count(v=>v!=null);int slot=0;
                for(int i=0;i<retainedSlots.Length;i++)if(retainedSlots[i]!=null) {
                    retained.SetTriangles(retainedSlots[i].Select(index=>remap[index]).ToArray(),slot++,true);
                    keptMaterials.Add(renderer.sharedMaterials[i]);summary.partitionTriangles+=retainedSlots[i].Count/3;
                }
                // Preserve the original renderer's culling/sorting centre for every retained pass.
                retained.bounds=mesh.bounds;
                if(!assetRoot||assetVertices+retained.vertexCount>150000) {
                    if(assetPart>=64)throw new InvalidOperationException("Le Mans generated-asset budget exceeded.");
                    AssetDatabase.CreateAsset(retained,meshFolder+"/lemans-spatial-"+(assetPart++).ToString("00")+".asset");assetRoot=retained;assetVertices=0;
                } else AssetDatabase.AddObjectToAsset(retained,assetRoot);
                assetVertices+=retained.vertexCount;
                var go=new GameObject(retained.name,typeof(MeshFilter),typeof(MeshRenderer));go.layer=filter.gameObject.layer;go.transform.SetParent(parent,false);
                go.GetComponent<MeshFilter>().sharedMesh=retained;var target=go.GetComponent<MeshRenderer>();EditorUtility.CopySerialized(renderer,target);
                target.sharedMaterials=keptMaterials.ToArray();GameObjectUtility.SetStaticEditorFlags(go,GameObjectUtility.GetStaticEditorFlags(filter.gameObject));
                summary.chunks++;summary.retainedRenderers++;summary.partitionVertices+=kept.Length;
            }
            renderer.enabled=false;summary.sources++;summary.originalTriangles+=sourceTriangles;summary.originalVertices+=mesh.vertexCount;
        }
        if(summary.originalTriangles!=summary.partitionTriangles)throw new InvalidOperationException("Partition changed triangle count.");
        AssetDatabase.SaveAssets();
        foreach(string path in Directory.GetFiles(meshFolder,"*.asset"))
            if(new FileInfo(path).Length>=90L*1024*1024)throw new InvalidOperationException("Generated Le Mans mesh asset exceeds size budget: "+path);
        if(summary.sources!=1||summary.retainedRenderers!=1)throw new InvalidOperationException("Expected one partitioned model with its transparent pass retained.");
        EditorSceneManager.MarkSceneDirty(graphics.scene);
        Debug.Log("LE_MANS_BUILDINGS_PARTITION "+context+" "+JsonUtility.ToJson(summary));
        return summary;
    }
    public static void Restore(GameObject graphics) {
        foreach(var renderer in graphics.GetComponentsInChildren<MeshRenderer>(true)) {
            if(!renderer)continue;
            var chunks=renderer.transform.Find(ChunkRoot);
            if(!chunks)continue;
            Object.DestroyImmediate(chunks.gameObject);renderer.enabled=true;
        }
    }
}
}
