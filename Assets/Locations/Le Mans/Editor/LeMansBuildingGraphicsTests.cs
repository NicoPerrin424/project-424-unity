using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Perrinn424.EditorTools;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class LeMansBuildingGraphicsTests
{
    [StructLayout(LayoutKind.Explicit)] struct Bits {
        [FieldOffset(0)] public float f;
        [FieldOffset(0)] public uint n;
    }
    sealed class Attributes {
        public Vector3[] p,n;public Vector4[] t;public Color[] c;
        public List<Vector4>[] uv=new List<Vector4>[8];
        public Attributes(Mesh mesh) {
            p=mesh.vertices;n=mesh.normals;t=mesh.tangents;c=mesh.colors;
            for(int i=0;i<8;i++)if(mesh.HasVertexAttribute((VertexAttribute)((int)VertexAttribute.TexCoord0+i))) {
                uv[i]=new List<Vector4>();mesh.GetUVs(i,uv[i]);
            }
        }
        void Add(ref ulong hash,float value) {unchecked{hash=(hash^new Bits {f=value}.n)*1099511628211UL;}}
        void Add(ref ulong hash,Vector4 v) {Add(ref hash,v.x);Add(ref hash,v.y);Add(ref hash,v.z);Add(ref hash,v.w);}
        public ulong Triangle(int a,int b,int d) {
            ulong h=14695981039346656037UL;
            foreach(int i in new[]{a,b,d}) {
                Add(ref h,p[i]);if(n.Length>0)Add(ref h,n[i]);if(t.Length>0)Add(ref h,t[i]);if(c.Length>0)Add(ref h,(Vector4)c[i]);
                for(int channel=0;channel<8;channel++)if(uv[channel]!=null)Add(ref h,uv[channel][i]);
            }
            return h;
        }
    }
    static List<ulong> Triangles(Mesh mesh,int submesh) {
        var attributes=new Attributes(mesh);var indices=mesh.GetIndices(submesh);var result=new List<ulong>(indices.Length/3);
        for(int i=0;i<indices.Length;i+=3)result.Add(attributes.Triangle(indices[i],indices[i+1],indices[i+2]));
        return result;
    }
    [Test] public void PartitionRetainsEveryTriangleAttributeMaterialAndRendererSetting() {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");
        var graphics=GameObject.Find("Le Mans Environment");int sources=0,chunks=0;
        foreach(var original in graphics.GetComponentsInChildren<MeshRenderer>(true)) {
            var root=original.transform.Find(LeMansBuildingGraphics.ChunkRoot);if(!root)continue;sources++;
            Assert.That(original.enabled,Is.False);
            var sourceMesh=original.GetComponent<MeshFilter>().sharedMesh;
            foreach(var material in original.sharedMaterials.Distinct()) {
                var expected=new List<ulong>();
                for(int slot=0;slot<sourceMesh.subMeshCount;slot++)if(original.sharedMaterials[slot]==material)expected.AddRange(Triangles(sourceMesh,slot));
                var actual=new List<ulong>();
                foreach(var piece in root.GetComponentsInChildren<MeshRenderer>()) {
                    var mesh=piece.GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(piece.enabled,Is.True);Assert.That(piece.transform.localPosition,Is.EqualTo(Vector3.zero));
                    Assert.That(piece.transform.localRotation,Is.EqualTo(Quaternion.identity));Assert.That(piece.transform.localScale,Is.EqualTo(Vector3.one));
                    Assert.That(root.localPosition,Is.EqualTo(Vector3.zero));Assert.That(root.localRotation,Is.EqualTo(Quaternion.identity));Assert.That(root.localScale,Is.EqualTo(Vector3.one));
                    Assert.That(piece.shadowCastingMode,Is.EqualTo(original.shadowCastingMode));Assert.That(piece.receiveShadows,Is.EqualTo(original.receiveShadows));
                    Assert.That(piece.gameObject.layer,Is.EqualTo(original.gameObject.layer));
                    for(int s=0;s<mesh.subMeshCount;s++)if(piece.sharedMaterials[s]==material)actual.AddRange(Triangles(mesh,s));
                }
                expected.Sort();actual.Sort();Assert.That(actual,Is.EqualTo(expected),original.name+" material "+material.name);
            }
            chunks+=root.GetComponentsInChildren<MeshRenderer>().Length;
        }
        Assert.That(sources,Is.GreaterThanOrEqualTo(1));Assert.That(chunks,Is.GreaterThan(sources));
    }

    [Test] public void ChunksKeepFixedOpaqueOrCutoutPolicyAndBoundedAssets() {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");
        var root=GameObject.Find("Le Mans Environment");int chunks=0;
        foreach(var original in root.GetComponentsInChildren<MeshRenderer>(true)) {
            var group=original.transform.Find(LeMansBuildingGraphics.ChunkRoot);if(!group)continue;
            Assert.That(original.GetComponentInParent<Rigidbody>(),Is.Null);Assert.That(original.GetComponentInParent<LODGroup>(),Is.Null);
            foreach(var piece in group.GetComponentsInChildren<MeshRenderer>()) {
                if(piece.name.EndsWith("_retained")) {
                    Assert.That(piece.GetComponent<MeshFilter>().sharedMesh.bounds,Is.EqualTo(original.GetComponent<MeshFilter>().sharedMesh.bounds));
                    Assert.That(piece.sortingOrder,Is.EqualTo(original.sortingOrder));Assert.That(piece.sortingLayerID,Is.EqualTo(original.sortingLayerID));
                    Assert.That((UnityEditor.GameObjectUtility.GetStaticEditorFlags(piece.gameObject)&UnityEditor.StaticEditorFlags.BatchingStatic)==0,Is.True);
                } else Assert.That(Perrinn424.EditorTools.LeMansGraphicsOptimisation.CanBatch(piece,root.transform),Is.True,piece.name);
                chunks++;
            }
        }
        Assert.That(chunks,Is.GreaterThan(1));
        var files=Directory.GetFiles(LeMansBuildingGraphics.RootFolder,"*.asset",SearchOption.AllDirectories);Assert.That(files.Length,Is.InRange(1,128));
        foreach(string path in files)Assert.That(new FileInfo(path).Length,Is.LessThan(90L*1024*1024),path);
    }
    [Test] public void RebuildingBothScenesRetainsPartitionsAndValidMeshReferences() {
        SetupLeMansScene.RebuildScenes();
        foreach(string path in new[]{LeMansBuildingGraphics.DrivingScene,LeMansBuildingGraphics.LocationScene}) {
            EditorSceneManager.OpenScene(path);var root=GameObject.Find("Le Mans Environment");
            var source=root.GetComponentsInChildren<MeshRenderer>(true).Single(r=>r.transform.Find(LeMansBuildingGraphics.ChunkRoot));
            Assert.That(source.enabled,Is.False);
            foreach(var filter in source.transform.Find(LeMansBuildingGraphics.ChunkRoot).GetComponentsInChildren<MeshFilter>())
                Assert.That(filter.sharedMesh,Is.Not.Null,path+" / "+filter.name);
        }
    }
}
