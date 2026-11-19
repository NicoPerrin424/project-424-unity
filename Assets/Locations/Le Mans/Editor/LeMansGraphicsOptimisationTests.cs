using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Perrinn424.EditorTools;

public class LeMansGraphicsOptimisationTests
{
    GameObject environment, category, surface;
    Mesh mesh;
    Material material;
    MeshRenderer renderer;

    [SetUp]
    public void SetUp()
    {
        environment = new GameObject("Le Mans Environment");
        category = new GameObject("Visual Track Surface"); category.transform.SetParent(environment.transform);
        surface = new GameObject("Test road"); surface.transform.SetParent(category.transform);
        mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.forward, Vector3.right },
            triangles = new[] { 0, 1, 2 }, normals = new[] { Vector3.up, Vector3.up, Vector3.up } };
        mesh.RecalculateBounds();
        surface.AddComponent<MeshFilter>().sharedMesh = mesh;
        renderer = surface.AddComponent<MeshRenderer>();
        material = new Material(Shader.Find("Standard")) { name = "asph_mid" };
        renderer.sharedMaterial = material;
        GameObjectUtility.SetStaticEditorFlags(surface, StaticEditorFlags.OccludeeStatic);
    }
    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(environment); Object.DestroyImmediate(mesh); Object.DestroyImmediate(material);
    }
    [Test]
    public void FlatRoadCanLoseCastingButKerbsAndBanksCannot()
    {
        Assert.That(LeMansGraphicsOptimisation.CanRemoveShadow(renderer, environment.transform), Is.True);
        material.name = "Curbs";
        Assert.That(LeMansGraphicsOptimisation.CanRemoveShadow(renderer, environment.transform), Is.False);
        material.name = "asph_mid"; surface.transform.rotation = Quaternion.Euler(10, 0, 0);
        Assert.That(LeMansGraphicsOptimisation.CanRemoveShadow(renderer, environment.transform), Is.False);
    }
    [Test]
    public void OtherCategoriesAndMeshesWithRaisedEdgesKeepShadows()
    {
        category.name = "Structures & Dunlop Bridge";
        Assert.That(LeMansGraphicsOptimisation.CanRemoveShadow(renderer, environment.transform), Is.False);
        category.name = "Visual Track Surface";
        mesh.vertices = new[] { Vector3.zero, Vector3.forward + Vector3.up * .1f, Vector3.right };
        mesh.RecalculateBounds();
        Assert.That(LeMansGraphicsOptimisation.CanRemoveShadow(renderer, environment.transform), Is.False);
    }
    [Test]
    public void BatchingExcludesMovingMarkersGlassAndRigidBodies()
    {
        Assert.That(LeMansGraphicsOptimisation.CanBatch(renderer, environment.transform), Is.True);
        GameObjectUtility.SetStaticEditorFlags(surface, 0);
        Assert.That(LeMansGraphicsOptimisation.CanBatch(renderer, environment.transform), Is.False);
        GameObjectUtility.SetStaticEditorFlags(surface, StaticEditorFlags.OccludeeStatic);
        material.renderQueue = 3000;
        Assert.That(LeMansGraphicsOptimisation.CanBatch(renderer, environment.transform), Is.False);
        material.renderQueue = 2000; surface.AddComponent<Rigidbody>();
        Assert.That(LeMansGraphicsOptimisation.CanBatch(renderer, environment.transform), Is.False);
    }
    [Test]
    public void ApplyingPolicyPreservesReceivingMaterialsGeometryAndExistingFlags()
    {
        LeMansGraphicsOptimisation.Apply(environment);
        Assert.That(renderer.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off));
        Assert.That(renderer.receiveShadows, Is.True);
        Assert.That(renderer.sharedMaterial, Is.SameAs(material));
        Assert.That(surface.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
        Assert.That(GameObjectUtility.GetStaticEditorFlags(surface),
            Is.EqualTo(StaticEditorFlags.OccludeeStatic | StaticEditorFlags.BatchingStatic));
    }
    [Test]
    public void ExactRunoffDuplicateIsDisabledWhileObjectsAndCollidersRemain()
    {
        surface.name = "mesh_1660"; material.name = "greenconc";
        surface.AddComponent<MeshCollider>().sharedMesh = mesh;
        var duplicate = Object.Instantiate(surface, category.transform); duplicate.name = "mesh_1660.002";
        LeMansGraphicsOptimisation.Apply(environment);
        Assert.That(renderer.enabled, Is.True);
        Assert.That(duplicate.GetComponent<MeshRenderer>().enabled, Is.False);
        Assert.That(duplicate.activeSelf, Is.True);
        Assert.That(duplicate.GetComponent<MeshCollider>().enabled, Is.True);
        Assert.That(duplicate.GetComponent<MeshCollider>().sharedMesh, Is.SameAs(mesh));
        Assert.That(environment.GetComponentsInChildren<Collider>().Length, Is.EqualTo(2));
        Assert.That(LeMansDuplicateGeometry.DisableConfirmedRunoffDuplicates(environment), Is.Zero);
    }
    [Test]
    public void AttributeAndFacingDifferencesAreNotTreatedAsDuplicateSurfaces()
    {
        surface.name = "mesh_1660"; material.name = "greenconc";
        var duplicate = Object.Instantiate(surface, category.transform); duplicate.name = "mesh_1660.002";
        var changed = Object.Instantiate(mesh);
        try {
            duplicate.GetComponent<MeshFilter>().sharedMesh = changed;
            changed.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            Assert.That(LeMansDuplicateGeometry.SameSurface(renderer, duplicate.GetComponent<MeshRenderer>()), Is.False);
            changed.uv = new Vector2[0]; changed.triangles = new[] { 0, 2, 1 };
            Assert.That(LeMansDuplicateGeometry.SameSurface(renderer, duplicate.GetComponent<MeshRenderer>()), Is.False);
            Assert.That(duplicate.GetComponent<MeshRenderer>().enabled, Is.True);
        } finally { Object.DestroyImmediate(changed); }
    }
    [Test]
    public void MaterialTransparencyAndMissingKeeperPreventDisabling()
    {
        surface.name = "mesh_1660"; material.name = "greenconc";
        var duplicate = Object.Instantiate(surface, category.transform); duplicate.name = "mesh_1660.002";
        renderer.forceRenderingOff = true;
        Assert.That(LeMansDuplicateGeometry.SameSurface(renderer, duplicate.GetComponent<MeshRenderer>()), Is.False);
        renderer.forceRenderingOff = false;
        renderer.enabled = false;
        Assert.That(LeMansDuplicateGeometry.DisableConfirmedRunoffDuplicates(environment), Is.Zero);
        Assert.That(duplicate.GetComponent<MeshRenderer>().enabled, Is.True);
        renderer.enabled = true; material.renderQueue = 3000;
        Assert.That(LeMansDuplicateGeometry.SameSurface(renderer, duplicate.GetComponent<MeshRenderer>()), Is.False);
        material.renderQueue = 2000; var other = new Material(material);
        try {
            duplicate.GetComponent<MeshRenderer>().sharedMaterial = other;
            Assert.That(LeMansDuplicateGeometry.SameSurface(renderer, duplicate.GetComponent<MeshRenderer>()), Is.False);
        } finally { Object.DestroyImmediate(other); }
    }
    [Test]
    public void CyclicFaceOrderStillMatchesButMovedSurfacesDoNot()
    {
        material.name = "greenconc"; var duplicate = Object.Instantiate(surface, category.transform);
        var changed = Object.Instantiate(mesh);
        try {
            changed.triangles = new[] { 1, 2, 0 }; duplicate.GetComponent<MeshFilter>().sharedMesh = changed;
            Assert.That(LeMansDuplicateGeometry.SameSurface(renderer, duplicate.GetComponent<MeshRenderer>()), Is.True);
            duplicate.transform.position += Vector3.up * .001f;
            Assert.That(LeMansDuplicateGeometry.SameSurface(renderer, duplicate.GetComponent<MeshRenderer>()), Is.False);
        } finally { Object.DestroyImmediate(changed); }
    }
}

public class LeMansSavedRenderingTests
{
    [Test]
    public void SavedScenesAlreadyHaveConfirmedDuplicateRenderersDisabled()
    {
        foreach (var path in new[] { "Assets/Scenes/424 Le Mans Scene.unity", "Assets/Locations/Le Mans/Le Mans Location Scene.unity" }) {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path);
            var environment = GameObject.Find("Le Mans Environment");
            Assert.That(environment, Is.Not.Null);
            Assert.That(LeMansDuplicateGeometry.DisableConfirmedRunoffDuplicates(environment), Is.Zero, path);
        }
    }
}
