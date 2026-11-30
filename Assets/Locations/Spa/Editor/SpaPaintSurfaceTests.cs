using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class SpaPaintSurfaceTests
{
    [Test] public void BroadWhiteYellowAndRunoffPaintFollowGroundWithoutChangingCollisionOrTextures()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var graphics = GameObject.Find("Spa Graphics"); var physics = GameObject.Find("Spa Physics");
        var colliders = physics.GetComponentsInChildren<MeshCollider>();
        var collisionMeshes = colliders.Select(c => c.sharedMesh).ToArray();
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(SetupSpaScene.Root + "Geometry/Spa_Graphics.fbx");
        var original = source.GetComponentsInChildren<MeshFilter>(true).Where(f => SpaPaintSurfaces.Names.Contains(f.name)).ToDictionary(f => f.name, f => f.sharedMesh);
        var originalVertices = original.ToDictionary(p => p.Key, p => p.Value.vertices);
        SpaPaintSurfaces.Repair();
        var ground = new SpaPaintSurfaces.Ground(graphics, physics);
        foreach (var filter in graphics.GetComponentsInChildren<MeshFilter>(true).Where(f => SpaPaintSurfaces.Names.Contains(f.name)))
        {
            var mesh = filter.sharedMesh; var before = original[filter.name]; var vertices = mesh.vertices;
            Assert.That(mesh, Is.Not.SameAs(before));
            Assert.That(Area(mesh, false), Is.EqualTo(Area(before, false)).Within(Area(before, false) * .00001), "Paint footprint stays intact.");
            Assert.That(Vector2.Distance(TextureMoment(mesh), TextureMoment(before)), Is.LessThan(.0002f), "Area-weighted texture coordinates stay intact, including clipped road boundaries.");
            Assert.That(mesh.normals.Length, Is.EqualTo(vertices.Length));
            Assert.That(mesh.tangents.Length, Is.EqualTo(vertices.Length));
            for (int i = 0; i < vertices.Length; i++)
            {
                var point = filter.transform.TransformPoint(vertices[i]);
                Assert.That(ground.TryHeight(point, out float height), Is.True, filter.name + " " + i);
                Assert.That(point.y - height, Is.InRange(.001f, .010f), filter.name + " " + i);
            }
            Assert.That(filter.GetComponent<MeshRenderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
            Assert.That(filter.GetComponentsInChildren<MeshRenderer>(true).All(r => r.shadowCastingMode == ShadowCastingMode.Off), Is.True);
            Assert.That(before.vertices, Is.EqualTo(originalVertices[filter.name]), "The archived FBX stays unchanged.");
        }
        Assert.That(physics.GetComponentsInChildren<MeshCollider>(), Is.EqualTo(colliders));
        Assert.That(colliders.Select(c => c.sharedMesh), Is.EqualTo(collisionMeshes));
        Assert.That(graphics.GetComponentsInChildren<Collider>(true), Is.Empty);
    }

    [Test] public void ChicaneWhitePaintKeepsCoveringTheOriginallyLowerYellowLayer()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var filters = GameObject.Find("Spa Graphics").GetComponentsInChildren<MeshFilter>(true);
        var white = filters.Single(f => f.name == "GROUND_GR_4"); var yellow = filters.Single(f => f.name == "GROUND_GR_5");
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(SetupSpaScene.Root + "Geometry/Spa_Graphics.fbx").GetComponentsInChildren<MeshFilter>(true);
        var point = new Vector3(-80.41703f, -7, 220.06763f);
        float original = Height(source.Single(f => f.name == white.name).sharedMesh, white.transform, point) - Height(source.Single(f => f.name == yellow.name).sharedMesh, yellow.transform, point);
        float fitted = Height(white.sharedMesh, white.transform, point) - Height(yellow.sharedMesh, yellow.transform, point);
        Assert.That(original, Is.GreaterThan(0));
        Assert.That(fitted, Is.GreaterThan(0), "Fitting must not reveal a yellow stripe that the authored white paint covers.");
        Assert.That(fitted, Is.EqualTo(original * SpaPaintSurfaces.HeightScale).Within(.0002f));
    }

    static float Height(Mesh mesh, Transform transform, Vector3 point)
    {
        var vertices = mesh.vertices; var indices = mesh.triangles; float height = float.NegativeInfinity;
        for (int i = 0; i < indices.Length; i += 3)
        {
            var a = transform.TransformPoint(vertices[indices[i]]); var b = transform.TransformPoint(vertices[indices[i + 1]]); var c = transform.TransformPoint(vertices[indices[i + 2]]);
            float denominator = (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
            if (Mathf.Abs(denominator) < .0000001f) continue;
            float u = ((point.x - a.x) * (c.z - a.z) - (point.z - a.z) * (c.x - a.x)) / denominator;
            float v = ((b.x - a.x) * (point.z - a.z) - (b.z - a.z) * (point.x - a.x)) / denominator;
            if (u < -.000001f || v < -.000001f || u + v > 1.000001f) continue;
            height = Mathf.Max(height, a.y + u * (b.y - a.y) + v * (c.y - a.y));
        }
        Assert.That(float.IsNegativeInfinity(height), Is.False, mesh.name);
        return height;
    }

    static Vector2 TextureMoment(Mesh mesh)
    {
        var vertices = mesh.vertices; var uv = mesh.uv; var indices = mesh.triangles; double area = 0, u = 0, v = 0;
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            var first = vertices[b] - vertices[a]; var second = vertices[c] - vertices[a];
            double weight = System.Math.Abs((double)first.x * second.y - (double)first.y * second.x);
            var mean = (uv[a] + uv[b] + uv[c]) / 3;
            area += weight; u += mean.x * weight; v += mean.y * weight;
        }
        return new Vector2((float)(u / area), (float)(v / area));
    }

    static double Area(Mesh mesh, bool texture)
    {
        var vertices = mesh.vertices; var uv = mesh.uv; var indices = mesh.triangles; double area = 0;
        for (int i = 0; i < indices.Length; i += 3)
        {
            var p = vertices[indices[i]]; var q = vertices[indices[i + 1]]; var r = vertices[indices[i + 2]];
            if (System.Math.Abs((double)(q.x - p.x) * (r.y - p.y) - (double)(q.y - p.y) * (r.x - p.x)) < .0000001) continue;
            Vector2 a = texture ? uv[indices[i]] : new Vector2(vertices[indices[i]].x, vertices[indices[i]].y);
            Vector2 b = texture ? uv[indices[i + 1]] : new Vector2(vertices[indices[i + 1]].x, vertices[indices[i + 1]].y);
            Vector2 c = texture ? uv[indices[i + 2]] : new Vector2(vertices[indices[i + 2]].x, vertices[indices[i + 2]].y);
            area += System.Math.Abs((double)(b.x - a.x) * (c.y - a.y) - (double)(b.y - a.y) * (c.x - a.x)) * .5;
        }
        return area;
    }

    [Test] public void RepeatedRepairRetainsMeshReferencesAndDoesNotAccumulateHeightChanges()
    {
        EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        SpaPaintSurfaces.Repair();
        var filters = GameObject.Find("Spa Graphics").GetComponentsInChildren<MeshFilter>(true)
            .Where(f => SpaPaintSurfaces.Names.Contains(f.name) || (f.transform.parent.name == SpaGraphicsOptimization.ChunkRoot && SpaPaintSurfaces.Names.Contains(f.transform.parent.parent.name))).ToArray();
        var meshes = filters.Select(f => f.sharedMesh).ToArray();
        var vertices = meshes.Select(m => m.vertices).ToArray();
        SpaPaintSurfaces.Repair();
        for (int i = 0; i < filters.Length; i++)
        {
            Assert.That(filters[i].sharedMesh, Is.SameAs(meshes[i]));
            Assert.That(filters[i].sharedMesh.vertices, Is.EqualTo(vertices[i]));
        }
    }
}
