using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class SpaSurfaceTests
{
    [Test] public void RepairClosesPavedIslandWithoutChangingCollisionSurfaces()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var physics = GameObject.Find("Spa Physics");
        var colliders = physics.GetComponentsInChildren<MeshCollider>();
        var meshes = colliders.Select(c => c.sharedMesh).ToArray();
        SetupSpaScene.RepairSurfaceMaterials();
        var patch = GameObject.Find(SpaSurfacePatch.Name);
        Assert.That(patch, Is.Not.Null);
        Assert.That(patch.GetComponent<Collider>(), Is.Null, "Visual repair must not alter driving contacts or track limits.");
        Assert.That(patch.GetComponent<Renderer>().sharedMaterial.GetFloat("_Mode"), Is.Zero);
        var mesh = patch.GetComponent<MeshFilter>().sharedMesh;
        Assert.That(mesh.triangles.Length / 3, Is.EqualTo(4051));
        // The large runoff opening and the smaller adjacent legal-road triangle.
        var probe = new GameObject("Visual-only test probe");
        try {
            probe.transform.SetPositionAndRotation(patch.transform.position, patch.transform.rotation);
            probe.transform.localScale = patch.transform.lossyScale;
            var surface = probe.AddComponent<MeshCollider>(); surface.sharedMesh = mesh;
            Physics.SyncTransforms();
            foreach (var point in new[] { new Vector3(-895, 60, 1385), new Vector3(-910, 60, 1390), new Vector3(-878, 60, 1415) })
                Assert.That(surface.Raycast(new Ray(point, Vector3.down), out var hit, 20), Is.True, point.ToString());
        } finally { Object.DestroyImmediate(probe); }
        SetupSpaScene.RepairSurfaceMaterials();
        Assert.That(GameObject.Find(SpaSurfacePatch.Name).GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
        Assert.That(physics.GetComponentsInChildren<MeshCollider>(), Is.EqualTo(colliders));
        Assert.That(colliders.Select(c => c.sharedMesh), Is.EqualTo(meshes));
        var map = JsonUtility.FromJson<SetupSpaScene.TextureMap>(System.IO.File.ReadAllText(SetupSpaScene.Root + "texture-map.json"));
        foreach (var renderer in GameObject.Find("Spa Graphics").GetComponentsInChildren<MeshRenderer>(true))
            foreach (var material in renderer.sharedMaterials)
                if (map.entries.Single(e => e.material == material.name).mode == 0)
                    Assert.That(material.IsKeywordEnabled("_ALPHATEST_ON"), Is.False, material.name);
    }
}
