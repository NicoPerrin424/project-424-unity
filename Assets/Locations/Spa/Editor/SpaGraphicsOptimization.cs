using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

// Editor-only lossless spatial partition. Source FBX, materials and colliders are retained.
public static class SpaGraphicsOptimization
{
    public const string ChunkRoot="Spa spatial chunks";
    public const string MeshFolder="Assets/Locations/Spa/Spatial Graphics";
    const string LegacyMeshPath="Assets/Locations/Spa/Spa Spatial Meshes.asset";
    [Serializable] public class Summary {
        public float cellSize; public int sources,chunks,originalVertices,partitionVertices;
        public long originalTriangles,partitionTriangles;
    }
    [MenuItem("PERRINN 424/Circuits/Spa/Optimize graphics")]
    public static void Apply400() { Apply(400); }
    public static void Apply200() { Apply(200); }
    public static void ApplyFromEnvironment() {
        float size=float.Parse(Environment.GetEnvironmentVariable("SPA_CELL_SIZE")??"200",System.Globalization.CultureInfo.InvariantCulture);
        Apply(size);
    }
    public static void Apply(float cellSize) {
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Exit Play Mode first.");
        if(cellSize<50||cellSize>500)throw new ArgumentOutOfRangeException(nameof(cellSize));
        var scene=EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var graphics=GameObject.Find("Spa Graphics");if(!graphics)throw new InvalidOperationException("Spa graphics missing.");
        Restore(graphics);
        SpaPaintSurfaces.Apply(graphics,GameObject.Find("Spa Physics"));
        if(AssetDatabase.LoadMainAssetAtPath(LegacyMeshPath))AssetDatabase.DeleteAsset(LegacyMeshPath);
        if(AssetDatabase.IsValidFolder(MeshFolder))AssetDatabase.DeleteAsset(MeshFolder);
        AssetDatabase.CreateFolder("Assets/Locations/Spa","Spatial Graphics");
        var summary=new Summary {cellSize=cellSize};
        Mesh assetRoot=null;int assetVertices=0,assetPart=0;
        var sources=graphics.GetComponentsInChildren<MeshFilter>(true);
        foreach(var filter in sources) {
            var renderer=filter.GetComponent<MeshRenderer>();var mesh=filter.sharedMesh;
            if(!renderer||!renderer.enabled||!renderer.gameObject.activeInHierarchy||!mesh)continue;
            if(Mathf.Max(renderer.bounds.size.x,renderer.bounds.size.z)<=cellSize)continue;
            if(mesh.blendShapeCount!=0||mesh.bindposes.Length!=0)throw new InvalidOperationException("Expected unskinned static track mesh: "+filter.name);
            var vertices=mesh.vertices;
            var groups=new Dictionary<Vector2Int,List<int>[]>();
            long sourceTriangles=0;
            for(int s=0;s<mesh.subMeshCount;s++) {
                if(mesh.GetTopology(s)!=MeshTopology.Triangles)throw new InvalidOperationException("Non-triangle mesh: "+filter.name);
                int[] indices=mesh.GetIndices(s);sourceTriangles+=indices.Length/3;
                if(summary.originalTriangles+sourceTriangles>3000000)throw new InvalidOperationException("Spa partition triangle budget exceeded.");
                for(int i=0;i<indices.Length;i+=3) {
                    Vector3 center=filter.transform.TransformPoint((vertices[indices[i]]+vertices[indices[i+1]]+vertices[indices[i+2]])/3);
                    var key=new Vector2Int(Mathf.FloorToInt(center.x/cellSize),Mathf.FloorToInt(center.z/cellSize));
                    if(!groups.TryGetValue(key,out var slots)) {
                        if(groups.Count>=4096||summary.chunks+groups.Count>=20000)throw new InvalidOperationException("Spa partition chunk budget exceeded.");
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
                    if(assetPart>=64)throw new InvalidOperationException("Spa generated-asset budget exceeded.");
                    string assetPath=MeshFolder+"/spa-spatial-"+(assetPart++).ToString("00")+".asset";
                    AssetDatabase.CreateAsset(chunk,assetPath);assetRoot=chunk;assetVertices=0;
                } else AssetDatabase.AddObjectToAsset(chunk,assetRoot);
                assetVertices+=chunk.vertexCount;
                var go=new GameObject(chunk.name,typeof(MeshFilter),typeof(MeshRenderer));
                go.layer=filter.gameObject.layer;go.transform.SetParent(parent,false);
                go.GetComponent<MeshFilter>().sharedMesh=chunk;
                var target=go.GetComponent<MeshRenderer>();EditorUtility.CopySerialized(renderer,target);
                target.sharedMaterials=materials.ToArray();
                GameObjectUtility.SetStaticEditorFlags(go,GameObjectUtility.GetStaticEditorFlags(filter.gameObject));
                summary.chunks++;summary.partitionVertices+=originals.Length;
            }
            renderer.enabled=false;summary.sources++;summary.originalTriangles+=sourceTriangles;summary.originalVertices+=mesh.vertexCount;
        }
        if(summary.originalTriangles!=summary.partitionTriangles)throw new InvalidOperationException("Partition changed triangle count.");
        AssetDatabase.SaveAssets();
        foreach(string path in Directory.GetFiles(MeshFolder,"*.asset"))
            if(new FileInfo(path).Length>=90L*1024*1024)throw new InvalidOperationException("Generated Spa mesh asset exceeds size budget: "+path);
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
        Directory.CreateDirectory("PerformanceResults");
        File.WriteAllText("PerformanceResults/partition-"+cellSize+".json",JsonUtility.ToJson(summary,true));
        Debug.Log("SPA_PARTITION "+JsonUtility.ToJson(summary));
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
