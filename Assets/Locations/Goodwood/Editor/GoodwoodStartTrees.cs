using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Perrinn424
{
    static class GoodwoodStartTrees
    {
        const string Directory = "Assets/Locations/Goodwood/";
        const string TreeName = "Start straight trees";

        // Along and across the standing-start beam, height, crown width, atlas variant and yaw.
        static readonly float[,] Trees = {
            { 12, -8.7f, 15, 15, 0, 7 }, { 20, 8.1f, 16, 16, 1, 31 },
            { 32, -7.4f, 17, 18, 2, 18 }, { 44, 8.6f, 15, 16, 0, 41 },
            { 51, -13, 12, 11, 1, 27 }, { 66, -7.6f, 16, 16, 1, 13 },
            { 75, 8.7f, 17, 18, 2, 30 }, { 89, 15, 13, 12, 0, 5 },
            { 96, -10, 16, 15, 0, 40 }, { 117, 8.4f, 17, 16, 1, 25 },
            { 126, -14, 13, 12, 2, 14 }, { 147, -9, 16, 17, 2, 36 },
            { 156, 14, 14, 13, 0, 5 }, { 175, 9, 15, 15, 0, 38 }
        };

        internal static GameObject Add(Transform track, Transform gate)
        {
            var surfaces = track.GetComponentsInChildren<MeshCollider>()
                .Where(collider => collider.sharedMaterial && collider.sharedMaterial.name == "Grass").ToArray();
            var hay = track.Find("GunnarHay").GetComponent<MeshCollider>();
            const float clearHalfWidth = 5.75f;
            var instances = new CombineInstance[Trees.GetLength(0)];
            Physics.SyncTransforms();
            for (int i = 0; i < instances.Length; i++)
            {
                float across = Trees[i, 1];
                float width = Trees[i, 3];
                float setback = Mathf.Max(Mathf.Abs(across), clearHalfWidth + width / 2f);
                Vector3 point = gate.TransformPoint(Mathf.Sign(across) * setback, 0, Trees[i, 0]);
                var ray = new Ray(point + Vector3.up * 12f, Vector3.down);
                if (hay.Raycast(ray, out _, 24f))
                    throw new InvalidOperationException($"Goodwood start tree {i + 1} overlaps the hay barrier.");
                float height = float.NegativeInfinity;
                foreach (var surface in surfaces)
                    if (surface.Raycast(ray, out var hit, 24f)) height = Mathf.Max(height, hit.point.y);
                if (float.IsNegativeInfinity(height))
                    throw new InvalidOperationException($"Goodwood start tree {i + 1} has no terrain.");

                point.y = height - .15f;
                instances[i] = new CombineInstance {
                    mesh = TreeMesh(Trees[i, 2], width, (int)Trees[i, 4]),
                    transform = track.worldToLocalMatrix * Matrix4x4.TRS(point, Quaternion.Euler(0, Trees[i, 5], 0), Vector3.one)
                };
            }

            var mesh = new Mesh { name = TreeName };
            mesh.CombineMeshes(instances);
            foreach (var instance in instances) Object.DestroyImmediate(instance.mesh);
            const string meshPath = Directory + "Start Trees.asset";
            var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (savedMesh)
            {
                EditorUtility.CopySerialized(mesh, savedMesh);
                Object.DestroyImmediate(mesh);
            }
            else
            {
                savedMesh = mesh;
                AssetDatabase.CreateAsset(savedMesh, meshPath);
            }

            const string materialPath = Directory + "Start Broadleaf.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (!material)
            {
                material = new Material(Shader.Find("Perrinn424/GoodwoodFoliage")) {
                    mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Directory + "Start Broadleaf.png")
                };
                AssetDatabase.CreateAsset(material, materialPath);
            }

            var trees = new GameObject(TreeName);
            trees.transform.SetParent(track, false);
            trees.AddComponent<MeshFilter>().sharedMesh = savedMesh;
            var renderer = trees.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.TwoSided;
            return trees;
        }

        internal static Mesh TreeMesh(float height, float width, int variant)
        {
            const int cards = 3;
            var vertices = new Vector3[cards * 4];
            var uv = new Vector2[vertices.Length];
            var indices = new int[cards * 6];
            float left = (variant + .008f) / 3f;
            float right = (variant + .992f) / 3f;
            for (int i = 0; i < cards; i++)
            {
                Vector3 half = Quaternion.Euler(0, i * 60f, 0) * Vector3.right * (width / 2f);
                Vector3 top = Vector3.up * height;
                int vertex = i * 4;
                vertices[vertex] = -half;
                vertices[vertex + 1] = half;
                vertices[vertex + 2] = -half + top;
                vertices[vertex + 3] = half + top;
                uv[vertex] = new Vector2(left, .004f);
                uv[vertex + 1] = new Vector2(right, .004f);
                uv[vertex + 2] = new Vector2(left, .992f);
                uv[vertex + 3] = new Vector2(right, .992f);
                int face = i * 6;
                indices[face] = vertex;
                indices[face + 1] = vertex + 2;
                indices[face + 2] = vertex + 1;
                indices[face + 3] = vertex + 1;
                indices[face + 4] = vertex + 2;
                indices[face + 5] = vertex + 3;
            }
            return new Mesh {
                vertices = vertices, uv = uv, triangles = indices,
                normals = Enumerable.Repeat(Vector3.up, vertices.Length).ToArray()
            };
        }
    }
}
