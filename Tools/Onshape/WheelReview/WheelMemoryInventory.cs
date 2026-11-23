using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;

public static class WheelMemoryInventory
{
    [Serializable] public class Entry {
        public string type,name,shader;
        public long bytes;
        public int vertices,submeshes,width,height,references;
        public bool readable,instancing;
    }
    [Serializable] public class Snapshot {
        public string variant;
        public long allocated,reserved,monoUsed;
        public int objects;
        public bool truncated;
        public List<Entry> entries=new List<Entry>();
    }
    public static void Write(string path,string variant) {
        var report=new Snapshot {variant=variant,allocated=Profiler.GetTotalAllocatedMemoryLong(),reserved=Profiler.GetTotalReservedMemoryLong(),monoUsed=Profiler.GetMonoUsedSizeLong()};
        var references=new Dictionary<Mesh,int>();
        foreach(var filter in UnityEngine.Object.FindObjectsOfType<MeshFilter>(true).Take(20000))if(filter.sharedMesh){references.TryGetValue(filter.sharedMesh,out int count);references[filter.sharedMesh]=count+1;}
        foreach(Type type in new[]{typeof(Mesh),typeof(Texture),typeof(Material),typeof(Shader),typeof(RenderTexture)}) {
            var items=Resources.FindObjectsOfTypeAll(type);report.objects+=items.Length;if(items.Length>20000)report.truncated=true;
            foreach(var obj in items.Take(20000)) {
                if(type==typeof(Texture)&&obj is RenderTexture)continue;
                var entry=new Entry {type=type.Name,name=obj.name,bytes=Profiler.GetRuntimeMemorySizeLong(obj)};
                if(obj is Mesh mesh){entry.vertices=mesh.vertexCount;entry.readable=mesh.isReadable;entry.submeshes=mesh.subMeshCount;references.TryGetValue(mesh,out entry.references);}
                if(obj is Texture texture){entry.width=texture.width;entry.height=texture.height;}
                if(obj is Material material){entry.shader=material.shader?material.shader.name:"missing";entry.instancing=material.enableInstancing;}
                report.entries.Add(entry);
            }
        }
        report.entries=report.entries.OrderByDescending(x=>x.bytes).ToList();
        File.WriteAllText(path,JsonUtility.ToJson(report));
        Debug.Log("WHEEL_MEMORY_INVENTORY "+path+" allocated="+report.allocated);
    }
}
