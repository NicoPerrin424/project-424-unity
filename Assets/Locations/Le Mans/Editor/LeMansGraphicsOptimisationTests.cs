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
}
