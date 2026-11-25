using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace Perrinn424.EditorTools
{
    // One-time reviewed geometry operation. Refuses to deform already-restored or subsequently edited assets.
    public static class Perrinn424WindowRearEdge
    {
        public const float RearwardMetres = .0338976383f;
        const string Folder = "Assets/424 3D Model/Car Onshape 2026/Body Panels/";
        const string ReportPath = "Tools/Onshape/window-rear-edge-report.json";
        [Serializable] class Point { public float x,y,z; public Vector3 Unity => new Vector3(y,z,x); }
        [Serializable] class Edge { public string id; public Point[] vertices; }
        [Serializable] class Body { public Edge[] edges; }
        [Serializable] class Edges { public Body[] bodies; }
        [Serializable] public class Entry { public string path,beforeSha256,afterSha256; public int vertices,triangles,moved,snapped,folded; public float minJacobian,maximumMovementMm; }
        [Serializable] public class Report { public string oldMicroversion="f2e07ba5cf70636496158e6d",newMicroversion="a14a666e9ecb2b082cb5666f"; public float longitudinalOffsetMm=RearwardMetres*1000,parallelEdgeGapMm=25,retainedSillRiseMm=30; public List<Entry> meshes=new List<Entry>(); }
        static Vector3[][] oldEdges,newEdges;

        public static void Apply()
        {
            if(File.Exists(ReportPath)) {
                var previous=JsonUtility.FromJson<Report>(File.ReadAllText(ReportPath));
                if(previous.meshes.Count==6 && previous.meshes.All(e=>Hash(e.path)==e.afterSha256)) { Debug.Log("424_WINDOW_REAR_EDGE_ALREADY_APPLIED");return; }
                throw new InvalidOperationException("Window assets differ from the recorded restoration. Review the new source before another geometry operation.");
            }
            var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"-windowCad");
            string cad=index>=0 && index+1<args.Length?args[index+1]:"Private/Onshape/Window-HUD-review";
            oldEdges=LoadEdges(cad,"old");newEdges=LoadEdges(cad,"new");
            var report=new Report();
            foreach(int lod in new[]{0,1}) foreach(string part in new[]{"Carbon interior","White exterior","Glass"}) {
                string path=Folder+part+" LOD"+lod+".asset";
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);if(!mesh)throw new Exception("Missing window mesh "+path);
                var entry=new Entry{path=path,beforeSha256=Hash(path),vertices=mesh.vertexCount,triangles=mesh.triangles.Length/3,minJacobian=1};
                var before=mesh.vertices;var points=(Vector3[])before.Clone();var normals=mesh.normals;var tangents=mesh.tangents;
                for(int i=0;i<points.Length;i++) {
                    var p=before[i];var next=Map(p);bool snapped=SnapRear(p,ref next,lod==1 && part=="Glass"?.002f:.00025f);
                    float movement=(next-p).magnitude;if(movement<1e-8f)continue;
                    entry.moved++;if(snapped)entry.snapped++;entry.maximumMovementMm=Mathf.Max(entry.maximumMovementMm,movement*1000);
                    var derivatives=Derivatives(p);float determinant=1+derivatives.z;entry.minJacobian=Mathf.Min(entry.minJacobian,determinant);
                    if(determinant<=.45f)throw new Exception("Unsafe window deformation Jacobian");
                    points[i]=next;
                    if(normals.Length==points.Length)normals[i]=Normal(normals[i],derivatives).normalized;
                    if(tangents.Length==points.Length) {
                        var t=tangents[i];var tangent=new Vector3(t.x,t.y,t.z+Vector3.Dot(derivatives,new Vector3(t.x,t.y,t.z)));
                        if(normals.Length==points.Length)tangent-=normals[i]*Vector3.Dot(normals[i],tangent);
                        tangent.Normalize();tangents[i]=new Vector4(tangent.x,tangent.y,tangent.z,t.w);
                    }
                }
                var triangles=mesh.triangles;
                for(int t=0;t<triangles.Length;t+=3) {
                    int a=triangles[t],b=triangles[t+1],c=triangles[t+2];
                    var oldNormal=Vector3.Cross(before[b]-before[a],before[c]-before[a]);
                    var newNormal=Vector3.Cross(points[b]-points[a],points[c]-points[a]);
                    if(oldNormal.sqrMagnitude<1e-20f)continue;
                    if(newNormal.sqrMagnitude<1e-20f || Vector3.Dot(newNormal,Normal(oldNormal,Derivatives((before[a]+before[b]+before[c])/3)))<=0)entry.folded++;
                }
                if(entry.folded!=0)throw new Exception("Window restoration folds "+entry.folded+" triangles in "+path);
                if(part=="Glass") {
                    Func<Vector3,bool> side=p=>Mathf.Abs(p.x)>.30f && p.z>.84f && p.z<1.36f;
                    float oldBottom=before.Where(side).Min(p=>p.y),newBottom=points.Where(side).Min(p=>p.y);
                    if(Mathf.Abs(newBottom-oldBottom)>1e-7f)throw new Exception("Raised window sill changed");
                }
                mesh.vertices=points;mesh.normals=normals;mesh.tangents=tangents;mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
                report.meshes.Add(entry);
            }
            AssetDatabase.SaveAssets();
            foreach(var entry in report.meshes)entry.afterSha256=Hash(entry.path);
            Directory.CreateDirectory("Tools/Onshape");File.WriteAllText(ReportPath,JsonUtility.ToJson(report,true)+"\n");
            Debug.Log("424_WINDOW_REAR_EDGE_RESTORED "+JsonUtility.ToJson(report));
        }

        static float Smooth(float a,float b,float value) { float t=Mathf.Clamp01((value-a)/(b-a));return t*t*t*(t*(t*6-15)+10); }
        static float Offset(Vector3 p) => RearwardMetres*Smooth(1.02f,1.165f,p.z)*(1-Smooth(1.30f,1.43f,p.z))
            *Smooth(.30f,.325f,Mathf.Abs(p.x))*(1-Smooth(.385f,.43f,Mathf.Abs(p.x)))
            *Smooth(.58f,.66f,p.y)*(1-Smooth(.85f,.93f,p.y));
        static Vector3 Map(Vector3 p) => p+Vector3.forward*Offset(p);
        static Vector3 Derivatives(Vector3 p) {
            const float h=.00002f;
            return new Vector3((Offset(p+Vector3.right*h)-Offset(p-Vector3.right*h))/(2*h),
                (Offset(p+Vector3.up*h)-Offset(p-Vector3.up*h))/(2*h),
                (Offset(p+Vector3.forward*h)-Offset(p-Vector3.forward*h))/(2*h));
        }
        static Vector3 Normal(Vector3 n,Vector3 d) { float z=n.z/(1+d.z);return new Vector3(n.x-d.x*z,n.y-d.y*z,z); }
        static Vector3[][] LoadEdges(string folder,string state) => new[]{"left","right"}
            .SelectMany(side=>JsonUtility.FromJson<Edges>(File.ReadAllText(Path.Combine(folder,side+"-"+state+"-edges.json"))).bodies)
            .SelectMany(b=>b.edges).Select(e=>e.vertices.Select(v=>v.Unity).ToArray())
            .Where(p=>p.Average(v=>v.z)>1.20f && p.Max(v=>v.y)-p.Min(v=>v.y)>.025f).ToArray();
        static bool SnapRear(Vector3 original,ref Vector3 mapped,float tolerance) {
            if(original.z<1.165f || original.y<.700f || original.y>.839f || Mathf.Abs(original.x)<.32f || Mathf.Abs(original.x)>.39f)return false;
            float nearest=float.PositiveInfinity;
            foreach(var edge in newEdges)for(int i=1;i<edge.Length;i++) {
                var a=edge[i-1];var v=edge[i]-a;float length=v.sqrMagnitude;if(length<1e-15f)continue;
                var point=a+v*Mathf.Clamp01(Vector3.Dot(original-a,v)/length);nearest=Mathf.Min(nearest,(point-original).sqrMagnitude);
            }
            if(nearest>tolerance*tolerance)return false;
            float best=(tolerance+.00015f)*(tolerance+.00015f);Vector3 snapped=mapped;bool found=false;
            foreach(var edge in oldEdges)for(int i=1;i<edge.Length;i++) {
                var a=edge[i-1];var b=edge[i];if(Mathf.Abs(b.y-a.y)<1e-9f)continue;
                float t=(original.y-a.y)/(b.y-a.y);if(t<0 || t>1)continue;
                var point=Vector3.Lerp(a,b,t);point.y=original.y;float distance=(point-mapped).sqrMagnitude;
                if(distance<best){best=distance;snapped=point;found=true;}
            }
            if(found)mapped=snapped;
            return found;
        }
        static string Hash(string path) { using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))).Replace("-","").ToLowerInvariant(); }
    }
}
