using System.Collections;
using System.Linq;
using NUnit.Framework;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;

public sealed class SpaSceneTests
{
    [UnityTearDown] public IEnumerator LeavePlayModeAfterFailure()
    {
        if (EditorApplication.isPlaying) yield return new ExitPlayMode();
    }

    [Test] public void SavedPreviewHasSharedCarAndNoInheritedCircuitReferences()
    {
        var scene = EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        Assert.That(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(car), Is.EqualTo("Assets/424 Setups/PERRINN 424 Nordschleife.prefab"));
        Assert.That(car.GetComponent<Rigidbody>().mass, Is.EqualTo(740));
        Assert.That(car.GetComponentInChildren<Autopilot>(true).HasReference, Is.False);
        Assert.That(Object.FindObjectOfType<LapTimer>().startCounting, Is.False);
        Assert.That(Object.FindObjectOfType<LapTimer>().GetComponentsInChildren<LapSectorMark>().Select(m => m.sector).OrderBy(n => n), Is.EqualTo(new[] { 0, 1, 2 }));
        foreach (var root in scene.GetRootGameObjects()) foreach (var transform in root.GetComponentsInChildren<Transform>(true)) {
            Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject), Is.Zero, transform.name);
            Assert.That(transform.name.Contains("Silverstone"), Is.False, transform.name);
        }
        foreach (var behaviour in car.GetComponentsInChildren<MonoBehaviour>(true)) {
            var p = new SerializedObject(behaviour).GetIterator();
            while (p.Next(true)) if (p.propertyType == SerializedPropertyType.ObjectReference)
                Assert.That(p.objectReferenceValue is RecordedLap, Is.False, behaviour.name + "." + p.propertyPath);
        }
        var penalty = new SerializedObject(car.GetComponent<Perrinn424CollisionPenalty>());
        Assert.That(penalty.FindProperty("trackLimitsColliderPrefix").stringValue, Is.EqualTo("1ROAD_"));
        Assert.That(((Transform)penalty.FindProperty("trackLimitsSurface").objectReferenceValue).name, Is.EqualTo("Spa Physics"));
    }

    [Test] public void AllVisualMaterialsHaveMappedTexturesAndFoliageUsesCutouts()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var root = GameObject.Find("Spa Graphics");
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true)) foreach (var m in renderer.sharedMaterials) {
            Assert.That(m, Is.Not.Null, renderer.name);
            Assert.That(m.mainTexture, Is.Not.Null, m.name);
            Assert.That(m.shader.name, Is.EqualTo("Standard"));
            Assert.That(ShaderUtil.ShaderHasError(m.shader), Is.False, m.name);
            if (m.name.StartsWith("KERB_") || m.name.StartsWith("ROAD_")) { Assert.That(m.IsKeywordEnabled("_ALPHATEST_ON"), Is.False, m.name); Assert.That(m.GetFloat("_Mode"), Is.Zero, m.name); }
            if (m.name.StartsWith("TREE")) Assert.That(m.IsKeywordEnabled("_ALPHATEST_ON"), Is.True, m.name);
        }
    }

    [Test] public void PhysicalRoadSamplesHaveUpwardContactAcrossEverySection()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var root = GameObject.Find("Spa Physics");
        Assert.That(root.GetComponentsInChildren<MeshRenderer>(), Is.Empty);
        var colliders = root.GetComponentsInChildren<MeshCollider>();
        Assert.That(colliders.Length, Is.EqualTo(89));
        var roads = colliders.Where(c => c.name.StartsWith("1ROAD_")).ToArray();
        Assert.That(roads.Length, Is.EqualTo(58));
        Physics.SyncTransforms();
        foreach (var road in colliders) Assert.That(road.sharedMaterial, Is.Not.Null, road.name);
        foreach (var road in roads) {
            var vertices = road.sharedMesh.vertices; var indices = road.sharedMesh.triangles;
            for (int i = 0; i < indices.Length; i += 3 * Mathf.Max(1, indices.Length / 3 / 30)) {
                Vector3 point = road.transform.TransformPoint((vertices[indices[i]] + vertices[indices[i + 1]] + vertices[indices[i + 2]]) / 3);
                Assert.That(road.Raycast(new Ray(point + Vector3.up, Vector3.down), out var hit, 2), Is.True, road.name + " triangle " + i / 3);
                Assert.That(hit.normal.y, Is.GreaterThan(.7f), road.name);
                Assert.That(Mathf.Abs(hit.point.y - point.y), Is.LessThan(.015f), road.name);
            }
        }
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var below = Physics.RaycastAll(car.transform.position + Vector3.up, Vector3.down, 3);
        Assert.That(below.Any(h => h.collider.name.StartsWith("1ROAD_")), Is.True);
    }

    [UnityTest, Timeout(60000)] public IEnumerator SharedCarSettlesAndAcceptsManualAcceleration()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true)) {
            if (!b) continue;
            string name = b.GetType().Name;
            if (name == "MotionSystemsPlatform" || name.Contains("Streaming") || name.Contains("TelemetryLapWriter") || name.Contains("Dynisma") || name.Contains("LiveLink")) b.enabled = false;
        }
        yield return new EnterPlayMode();
        AudioListener.volume = 0;
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>();
        var input = car.GetComponentInChildren<Perrinn424Input>();
        Vector3 initial = body.position;
        double until = Time.timeAsDouble + 1;
        while (Time.timeAsDouble < until) yield return null;
        Assert.That(Mathf.Abs(body.position.y - initial.y), Is.LessThan(.6f));
        input.externalThrottle = .35f;
        until = Time.timeAsDouble + 2;
        while (Time.timeAsDouble < until) yield return null;
        input.externalThrottle = 0;
        Assert.That(body.velocity.magnitude, Is.GreaterThan(2));
        Assert.That(Vector3.Dot(body.position - initial, car.transform.forward), Is.GreaterThan(2));
        Assert.That(body.position.y, Is.GreaterThan(initial.y - 3));
        Assert.That(car.GetComponentInChildren<Autopilot>(true).IsOn, Is.False);
        yield return new ExitPlayMode();
    }
}
