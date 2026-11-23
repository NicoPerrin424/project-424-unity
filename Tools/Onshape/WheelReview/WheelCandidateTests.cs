using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using Object=UnityEngine.Object;

public sealed class WheelCandidateTests
{
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    static string PathOf(Transform t,GameObject root) {return AnimationUtility.CalculateTransformPath(t,root.transform);}
    static string Reference(Object value,GameObject root) {
        if(!value)return "null";
        Transform t=value is GameObject go?go.transform:(value as Component)?.transform;
        if(t&&(t==root.transform||t.IsChildOf(root.transform)))return "car:"+PathOf(t,root)+"|"+value.GetType().FullName;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value,out string guid,out long id);
        return guid+":"+id+":"+value.GetType().FullName;
    }
    static string Serialized(Component c,GameObject root) {
        var fields=new List<string>();var obj=new SerializedObject(c);var p=obj.GetIterator();
        bool enter=true;
        while(p.Next(enter)) {
            enter=p.propertyType!=SerializedPropertyType.ObjectReference;
            if(p.propertyPath.StartsWith("m_CorrespondingSourceObject")||p.propertyPath.StartsWith("m_PrefabInstance")||p.propertyPath.StartsWith("m_PrefabAsset")){enter=false;continue;}
            string v;
            switch(p.propertyType) {
                case SerializedPropertyType.ObjectReference:v=Reference(p.objectReferenceValue,root);break;
                case SerializedPropertyType.Float:v=p.doubleValue.ToString("R",Invariant);break;
                case SerializedPropertyType.Integer:case SerializedPropertyType.LayerMask:case SerializedPropertyType.ArraySize:v=p.longValue.ToString(Invariant);break;
                case SerializedPropertyType.Enum:v=p.intValue.ToString(Invariant);break;
                case SerializedPropertyType.Boolean:v=p.boolValue.ToString();break;
                case SerializedPropertyType.String:v=p.stringValue;break;
                case SerializedPropertyType.AnimationCurve:v=string.Join(";",p.animationCurveValue.keys.Select(k=>string.Join(",",new[]{k.time,k.value,k.inTangent,k.outTangent,k.inWeight,k.outWeight}.Select(f=>f.ToString("R",Invariant)))));break;
                default:continue;
            }
            fields.Add(p.propertyPath+"="+v);
        }return string.Join("\n",fields);
    }
    static Dictionary<string,string> Contracts(GameObject root) {
        var d=new Dictionary<string,string>();foreach(var c in root.GetComponentsInChildren<Component>(true)) {
            Assert.That(c,Is.Not.Null);if(c is Transform||c is Renderer||c is MeshFilter||c is LODGroup)continue;
            string path=PathOf(c.transform,root)+"|"+c.GetType().FullName+"|"+Array.IndexOf(c.GetComponents(c.GetType()),c);
            d.Add(path,Serialized(c,root));
        }return d;
    }
    [TestCase("Assets/424 Setups/PERRINN 424 base.prefab",WheelCandidate.Output)]
    [TestCase("Assets/424 Setups/PERRINN 424 Nordschleife.prefab",WheelCandidate.NordOutput)]
    public void SavedCandidatePreservesPhysicsSettingsAndEveryNonvisualContract(string source,string candidate) {
        var a=PrefabUtility.LoadPrefabContents(source);var b=PrefabUtility.LoadPrefabContents(candidate);
        try {
            var before=Contracts(a);var after=Contracts(b);Assert.That(after.Keys,Is.EquivalentTo(before.Keys));
            Assert.That(Serialized(b.transform.Find("424 Onshape Body").GetComponent<LODGroup>(),b),Is.EqualTo(Serialized(a.transform.Find("424 Onshape Body").GetComponent<LODGroup>(),a)),"Existing body LOD contract unchanged");
            foreach(var pair in before)Assert.That(after[pair.Key],Is.EqualTo(pair.Value),pair.Key);
            foreach(var wheel in a.GetComponentsInChildren<VPKinematicWheelCollider>(true)) {
                var other=b.GetComponentsInChildren<VPKinematicWheelCollider>(true).Single(w=>PathOf(w.transform,b)==PathOf(wheel.transform,a));
                wheel.GetVisualTransforms(out var s1,out var h1,out var p1);other.GetVisualTransforms(out var s2,out var h2,out var p2);
                var x=new[]{s1,h1,p1};var y=new[]{s2,h2,p2};
                for(int i=0;i<x.Length;i++) {Assert.That(PathOf(y[i],b),Is.EqualTo(PathOf(x[i],a)));Assert.That(y[i].localPosition,Is.EqualTo(x[i].localPosition));Assert.That(Quaternion.Angle(y[i].localRotation,x[i].localRotation),Is.LessThan(.0001));Assert.That(y[i].localScale,Is.EqualTo(x[i].localScale));}
            }
        }finally{PrefabUtility.UnloadPrefabContents(a);PrefabUtility.UnloadPrefabContents(b);}
    }
    [Test] public void CommonMeshesKeepTyresAndUseTheCorrectMotionGroupsWithoutLegacyDucts() {
        var car=PrefabUtility.LoadPrefabContents(WheelCandidate.Output);
        try {
            var wheels=car.GetComponentsInChildren<VPKinematicWheelCollider>(true);Assert.That(wheels.Length,Is.EqualTo(4));
            foreach(var wheel in wheels) {
                wheel.GetVisualTransforms(out var spin,out var hub,out _);
                var rotating=spin.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.StartsWith("CAD ")).ToArray();
                var fixedParts=hub.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.StartsWith("CAD ")).ToArray();
                Assert.That(rotating.Select(f=>f.name),Is.EquivalentTo(new[]{0,1}.SelectMany(level=>new[]{"rim","wheel nut","wheel hub","disc bell","brake disc"}.Select(name=>"CAD "+name+" LOD"+level))));
                Assert.That(fixedParts.Select(f=>f.name),Is.EquivalentTo(new[]{0,1}.SelectMany(level=>new[]{"brake caliper","wheel barrel"}.Select(name=>"CAD "+name+" LOD"+level))));
                Assert.That(spin.GetComponentsInChildren<MeshFilter>(true).Count(f=>f.name.EndsWith("_Tire")),Is.EqualTo(1));
                var rim=rotating.Single(f=>f.name=="CAD rim LOD0").sharedMesh;
                float radius=rim.vertices.Max(v=>new Vector2(v.y,v.z).magnitude);
                var properties=new SerializedObject(wheel);
                Assert.That(radius,Is.LessThan(properties.FindProperty("wheelProperties.rimRadius").floatValue+.001f));
                Assert.That(rim.bounds.size.x,Is.LessThan(properties.FindProperty("wheelProperties.rimWidth").floatValue+.001f));
                Quaternion old=spin.localRotation,caliper=hub.rotation;spin.localRotation=old*Quaternion.AngleAxis(90,Vector3.right);
                Assert.That(Quaternion.Angle(hub.rotation,caliper),Is.LessThan(.0001));spin.localRotation=old;
            }
            foreach(var group in car.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.StartsWith("CAD ")).GroupBy(f=>f.name)) {
                Assert.That(group.Count(),Is.EqualTo(4));Assert.That(group.Select(f=>f.sharedMesh).Distinct().Count(),Is.EqualTo(1));
                Assert.That(group.All(f=>f.transform.localScale==Vector3.one),Is.True);
            }
            Assert.That(car.GetComponentsInChildren<MeshFilter>(true).Any(f=>f.name.IndexOf("uprig",StringComparison.OrdinalIgnoreCase)>=0),Is.False);
            Assert.That(car.GetComponentsInChildren<MeshFilter>(true).Any(f=>WheelDuctCleanup.Names.Contains(f.name)),Is.False);
        }finally{PrefabUtility.UnloadPrefabContents(car);}
    }
    [Serializable] class InputPart {public string name;public float[] vertices,normals;public int[] triangles;}
    [Serializable] class InputParts {public InputPart[] parts;}
    static string VertexKey(Vector3 v,Vector3 n){return string.Join("|",new[]{v.x,v.y,v.z,n.x,n.y,n.z}.Select(x=>x.ToString("R",Invariant)));}
    [Test] public void CloseGeometryAndSharpNormalsAreUnchangedAndMeshesAreNotCpuReadable() {
        var input=JsonUtility.FromJson<InputParts>(System.IO.File.ReadAllText("Evidence/high-detail-input.json"));
        foreach(var part in input.parts) {
            var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(WheelCandidate.AssetFolder+"/"+part.name.Replace(' ','-')+".asset");
            Assert.That(mesh.isReadable,Is.False,part.name);Assert.That(mesh.vertexCount,Is.EqualTo(part.vertices.Length/3));Assert.That(mesh.GetIndexCount(0),Is.EqualTo((uint)part.triangles.Length));
            var expected=new HashSet<string>();
            for(int i=0;i<part.vertices.Length/3;i++)expected.Add(VertexKey(new Vector3(part.vertices[i*3],part.vertices[i*3+1],part.vertices[i*3+2]),new Vector3(part.normals[i*3],part.normals[i*3+1],part.normals[i*3+2])));
            var vertices=mesh.vertices;var normals=mesh.normals;Assert.That(vertices.Select((v,i)=>VertexKey(v,normals[i])).All(expected.Contains),Is.True,part.name+" close geometry or normals changed");
        }
    }
    [Test] public void DistanceLevelsLeaveTyresOutsideTheLodGroupAndUseFinishB() {
        var root=PrefabUtility.LoadPrefabContents(WheelCandidate.Output);
        try {
            var groups=root.GetComponentsInChildren<LODGroup>(true).Where(g=>g.name=="CAD wheel detail").ToArray();Assert.That(groups.Length,Is.EqualTo(4));
            foreach(var group in groups){var levels=group.GetLODs();Assert.That(levels.Length,Is.EqualTo(2));Assert.That(levels[0].screenRelativeTransitionHeight,Is.EqualTo(.16f));Assert.That(levels[1].screenRelativeTransitionHeight,Is.Zero);foreach(var level in levels){Assert.That(level.renderers.Length,Is.EqualTo(7));Assert.That(level.renderers.All(r=>r.name.StartsWith("CAD ")),Is.True);}}
            var filters=root.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.StartsWith("CAD ")).ToArray();Assert.That(filters.All(f=>f.GetComponent<MeshRenderer>().reflectionProbeUsage==(UnityEngine.Rendering.ReflectionProbeUsage.Simple)),Is.True);Assert.That(filters.All(f=>!f.sharedMesh.isReadable),Is.True);
            foreach(var filter in filters){var renderer=filter.GetComponent<MeshRenderer>();Assert.That(renderer.sharedMaterial.shader.name,Is.EqualTo("Standard"));Assert.That(renderer.sharedMaterial.GetFloat("_Mode"),Is.Zero);Assert.That(renderer.sharedMaterial.GetInt("_ZWrite"),Is.EqualTo(1));Assert.That(renderer.probeAnchor.name,Is.EqualTo("Reflection Probe Ext"));}
            var hub=filters.First(f=>f.name=="CAD wheel hub LOD0").GetComponent<MeshRenderer>().sharedMaterial;var nut=filters.First(f=>f.name=="CAD wheel nut LOD0").GetComponent<MeshRenderer>().sharedMaterial;
            Assert.That(nut,Is.Not.SameAs(hub));Assert.That(hub.color.r,Is.EqualTo(.31f).Within(.001f));Assert.That(nut.color.r,Is.EqualTo(.12f).Within(.001f));Assert.That(hub.GetFloat("_Metallic"),Is.GreaterThanOrEqualTo(.85f));Assert.That(hub.shader.name,Is.EqualTo(WheelCandidate.SteelShaderName));Assert.That(ShaderUtil.ShaderHasError(hub.shader),Is.False);
            var rim=filters.First(f=>f.name=="CAD rim LOD0").GetComponent<MeshRenderer>().sharedMaterial;Assert.That(rim.shader.name,Is.EqualTo("Standard"));var original=AssetDatabase.LoadAssetAtPath<Material>(WheelCandidate.OriginalRimMaterial);Assert.That(rim.GetTexture("_MainTex"),Is.SameAs(original.GetTexture("_MainTex")));Assert.That(rim.GetFloat("_Metallic"),Is.EqualTo(original.GetFloat("_Metallic")));Assert.That(rim.GetFloat("_Glossiness"),Is.EqualTo(original.GetFloat("_Glossiness")));Assert.That(rim.GetTexture("_BumpMap"),Is.Null);Assert.That(rim.GetTexture("_OcclusionMap"),Is.Null);
        }finally{PrefabUtility.UnloadPrefabContents(root);}
    }
    [UnityTest] [Timeout(60000)] public IEnumerator CandidateTurnsAndSpinsWithTheExistingPhysicsRig() {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity");
        var source=Object.FindObjectOfType<Perrinn424CarController>();Vector3 at=source.transform.position;Quaternion heading=source.transform.rotation;
        WheelCandidate.ApplyToSceneCar(source.gameObject);
        foreach(var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true))platform.enabled=false;
        foreach(var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))writer.enabled=false;
        foreach(var script in Object.FindObjectsOfType<MonoBehaviour>(true).Where(s=>s&&s.GetType().Name.IndexOf("Dynisma",StringComparison.OrdinalIgnoreCase)>=0))script.enabled=false;
        System.IO.Directory.CreateDirectory("Assets/WheelReview/Rig test");
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),"Assets/WheelReview/Rig test/424 Nordschleife Scene.unity");
        yield return new EnterPlayMode();
        yield return ExerciseCandidateRig();
        yield return new ExitPlayMode();
    }
    static IEnumerator ExerciseCandidateRig() {
        Vector3 at;Quaternion heading;
        AudioListener.volume=0;Time.timeScale=1;
        Debug.Log("CANDIDATE_RIG_CARS "+string.Join(";",Resources.FindObjectsOfTypeAll<Perrinn424CarController>().Take(16).Select(c=>c.name+" scene="+c.gameObject.scene.name+" active="+c.gameObject.activeInHierarchy)));
        Assert.That(Object.FindObjectOfType<Perrinn424CarController>(),Is.Not.Null,"Saved rig test scene must retain its active car");
        var controller=Object.FindObjectOfType<Perrinn424CarController>();var pilot=controller.GetComponentInChildren<Autopilot>(true);if(pilot&&pilot.IsOn)pilot.ToggleStatus();
        Assert.That(Drive424RaceGrid.TryPose(controller,1,out at,out heading),Is.True);controller.Reposition(at,heading);controller.GetComponent<Rigidbody>().velocity=Vector3.zero;
        bool right=false;controller.RaceGridHold=()=>false;
        Action drive=()=>{var input=controller.data.Get(Channel.Input);input[InputData.Throttle]=4000;input[InputData.Brake]=0;input[InputData.Steer]=right?-4000:4000;input[InputData.AutomaticGear]=(int)Gearbox.AutomaticGear.D;};
        controller.onBeforeUpdateBlocks+=drive;
        var wheel=controller.GetComponentsInChildren<VPKinematicWheelCollider>(true)[0];wheel.GetVisualTransforms(out var spin,out var hub,out _);
        Quaternion start=spin.rotation;bool spun=false,positive=false,negative=false;double until=Time.realtimeSinceStartupAsDouble+4;float initial=Time.time;
        while(Time.realtimeSinceStartupAsDouble<until) {
            right=Time.time-initial>2;
            yield return null;
            spun|=Quaternion.Angle(start,spin.rotation)>30;positive|=controller.steerAngle>1;negative|=controller.steerAngle< -1;
            foreach(var w in controller.GetComponentsInChildren<VPKinematicWheelCollider>(true)) {
                w.GetVisualTransforms(out var s,out var h,out _);Assert.That(Vector3.Distance(s.position,h.position),Is.LessThan(.025f),"Wheel and hub centres separate during suspension motion");
                Assert.That(h.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.name.StartsWith("CAD ")).All(f=>f.transform.localPosition==Vector3.zero),Is.True);
            }
        }
        controller.onBeforeUpdateBlocks-=drive;controller.RaceGridHold=null;
        Assert.That(spun,Is.True,"Wheel spin must animate the candidate parts");Assert.That(positive&&negative,Is.True,"Steering must work in both directions");
        Assert.That(controller.GetComponent<Rigidbody>().velocity.magnitude,Is.GreaterThan(1));
    }
    [UnityTearDown] public IEnumerator Cleanup() {if(Application.isPlaying)yield return new ExitPlayMode();}
}
