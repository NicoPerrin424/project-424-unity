using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class SpaGraphicsOptimizationTests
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
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var graphics=GameObject.Find("Spa Graphics");int sources=0,chunks=0;
        foreach(var original in graphics.GetComponentsInChildren<MeshRenderer>(true)) {
            var root=original.transform.Find(SpaGraphicsOptimization.ChunkRoot);if(!root)continue;sources++;
            Assert.That(original.enabled,Is.False);
            var sourceMesh=original.GetComponent<MeshFilter>().sharedMesh;
            for(int slot=0;slot<sourceMesh.subMeshCount;slot++) {
                var expected=Triangles(sourceMesh,slot);var actual=new List<ulong>();
                foreach(var piece in root.GetComponentsInChildren<MeshRenderer>()) {
                    var mesh=piece.GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(piece.enabled,Is.True);Assert.That(piece.transform.localPosition,Is.EqualTo(Vector3.zero));
                    Assert.That(piece.transform.localRotation,Is.EqualTo(Quaternion.identity));Assert.That(piece.transform.localScale,Is.EqualTo(Vector3.one));
                    Assert.That(root.localPosition,Is.EqualTo(Vector3.zero));Assert.That(root.localRotation,Is.EqualTo(Quaternion.identity));Assert.That(root.localScale,Is.EqualTo(Vector3.one));
                    Assert.That(piece.shadowCastingMode,Is.EqualTo(original.shadowCastingMode));Assert.That(piece.receiveShadows,Is.EqualTo(original.receiveShadows));
                    Assert.That(piece.gameObject.layer,Is.EqualTo(original.gameObject.layer));
                    for(int s=0;s<mesh.subMeshCount;s++)if(piece.sharedMaterials[s]==original.sharedMaterials[slot])actual.AddRange(Triangles(mesh,s));
                }
                expected.Sort();actual.Sort();Assert.That(actual,Is.EqualTo(expected),original.name+" material "+slot);
            }
            chunks+=root.GetComponentsInChildren<MeshRenderer>().Length;
        }
        Assert.That(sources,Is.GreaterThan(20));Assert.That(chunks,Is.GreaterThan(sources));
    }
    [Test] public void RebuildingTheDrivingSceneRetainsSpatialOptimization() {
        SetupSpaScene.Build();
        var graphics=GameObject.Find("Spa Graphics");
        Assert.That(graphics.GetComponentsInChildren<MeshRenderer>(true).Count(r=>r.transform.Find(SpaGraphicsOptimization.ChunkRoot)),Is.GreaterThan(20));
        Assert.That(GameObject.Find("Spa Physics").GetComponentsInChildren<MeshCollider>().Length,Is.EqualTo(89));
    }
    [Test] public void GeneratedAssetsFitOrdinaryGitStorage() {
        var paths=Directory.GetFiles(SpaGraphicsOptimization.MeshFolder,"*.asset");
        Assert.That(paths.Length,Is.InRange(1,64));
        foreach(string path in paths)Assert.That(new FileInfo(path).Length,Is.LessThan(90L*1024*1024),path);
    }
    [Test] public void CollisionTimingAndStagingContractsRemainIntact() {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var physics=GameObject.Find("Spa Physics");
        Assert.That(physics.GetComponentsInChildren<MeshCollider>().Length,Is.EqualTo(89));
        Assert.That(physics.GetComponentsInChildren<MeshCollider>().Count(c=>c.name.StartsWith("1ROAD_")),Is.EqualTo(58));
        Assert.That(GameObject.Find("Spa Graphics").GetComponentsInChildren<Collider>(true),Is.Empty);
        Assert.That(GameObject.Find("Spa Timing"),Is.Not.Null);
    }
    [Test] public void RestoreReturnsOriginalRenderersWithoutChangingSources() {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var graphics=GameObject.Find("Spa Graphics");
        var originals=graphics.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.transform.Find(SpaGraphicsOptimization.ChunkRoot)).ToArray();
        var meshes=originals.Select(r=>r.GetComponent<MeshFilter>().sharedMesh).ToArray();
        Assert.That(originals.Length,Is.GreaterThan(20));SpaGraphicsOptimization.Restore(graphics);
        for(int i=0;i<originals.Length;i++) {
            Assert.That(originals[i].enabled,Is.True);Assert.That(originals[i].GetComponent<MeshFilter>().sharedMesh,Is.SameAs(meshes[i]));
            Assert.That(originals[i].transform.Find(SpaGraphicsOptimization.ChunkRoot),Is.Null);
        }
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
    }
}
