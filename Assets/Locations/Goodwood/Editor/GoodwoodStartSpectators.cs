using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Perrinn424
{
    static class GoodwoodStartSpectators
    {
        // Atlas groups are placed along the outside of the straw walls, with gaps at trees.
        internal static void Add(Transform track, Transform gate)
        {
            var people = new GameObject("Start straight spectators");
            people.transform.SetParent(track, false);
            var firstAtlas = new List<CombineInstance>();
            var secondAtlas = new List<CombineInstance>();
            var grass = track.GetComponentsInChildren<MeshCollider>()
                .Where(collider => collider.sharedMaterial && collider.sharedMaterial.name == "Grass").ToArray();
            var hay = track.Find("GunnarHay").GetComponent<MeshCollider>();
            float[,] extraGroups = {
                { -2, -8.9f, 2, 1.76f }, { .5f, -7.2f, 3, 1.74f }, { 2.4f, -6.6f, 0, 1.76f },
                { 4.7f, -6.4f, 4, 1.80f }, { 7, -6.8f, 1, 1.72f }, { 9, -8.2f, 3, 1.77f },
                { 5.8f, -8.8f, 2, 1.77f }, { 10.4f, -7.6f, 0, 1.73f },
                { -1, 6.6f, 4, 1.8f }, { 1.4f, 6.8f, 1, 1.76f }, { 3.5f, 6.5f, 3, 1.73f },
                { 5.6f, 6.6f, 0, 1.8f }, { 7.8f, 6.7f, 2, 1.74f }, { 10.2f, 7.2f, 4, 1.76f },
                { 3.1f, 8.5f, 0, 1.82f }, { 7.8f, 8.8f, 1, 1.8f }, { 11.9f, 8.8f, 3, 1.77f }
            };
            float[,] existingGroups = {
                { 13, -5.5f, 0, 1.77f }, { 16, -5.5f, 1, 1.74f }, { 19, -5.6f, 2, 1.8f },
                { 14, 5.8f, 2, 1.81f }, { 17, 5.8f, 0, 1.73f }, { 21, 5.9f, 1, 1.77f },
                { 24, 5.8f, 2, 1.76f }, { 30, -5.7f, 1, 1.8f }, { 33, -5.6f, 0, 1.76f },
                { 36, -5.8f, 2, 1.78f }, { 39, -5.5f, 1, 1.75f },
                { 45, 5.9f, 2, 1.77f }, { 48, 5.9f, 1, 1.73f }, { 51, 6.0f, 0, 1.8f },
                { 53, 6.2f, 2, 1.75f }, { 57, 6.2f, 0, 1.74f }, { 62, -6f, 2, 1.8f },
                { 65, -5.8f, 0, 1.74f }, { 68, -5.8f, 1, 1.76f }
            };
            Rect[] regions = {
                Rect.MinMaxRect(.003f, .026f, .25f, .50f),
                Rect.MinMaxRect(.252f, .026f, .575f, .50f),
                Rect.MinMaxRect(.576f, .026f, .802f, .50f),
                Rect.MinMaxRect(.008f, .027f, .335f, .49f),
                Rect.MinMaxRect(.417f, .027f, .758f, .49f)
            };
            Physics.SyncTransforms();
            Place(existingGroups, false);
            Place(extraGroups, true);
            SaveSpectators(people.transform, "C", firstAtlas);
            SaveSpectators(people.transform, "B", secondAtlas);

            void Place(float[,] groups, bool additional)
            {
                for (int i = 0; i < groups.GetLength(0); i++)
                {
                    float across = groups[i, 1];
                    float sign = Mathf.Sign(across);
                    if (!additional) across += sign * (i < 3 ? 3f : 1.4f);
                    float along = groups[i, 0];
                    var atlasRegion = regions[(int)groups[i, 2]];
                    Vector3 point = gate.TransformPoint(across, 0, along);
                    var ray = new Ray(point + Vector3.up * 8, Vector3.down);
                    for (int step = 0; step < 7 && hay.Raycast(ray, out _, 16f); step++)
                    {
                        point += gate.right * (sign * .45f);
                        ray.origin = point + Vector3.up * 8;
                    }
                    if (hay.Raycast(ray, out _, 16f))
                        throw new InvalidOperationException($"Spectator group {i + 1} is inside the hay barrier.");
                    float ground = float.NegativeInfinity;
                    foreach (var surface in grass)
                        if (surface.Raycast(ray, out var hit, 16f)) ground = Mathf.Max(ground, hit.point.y);
                    if (float.IsNegativeInfinity(ground))
                        throw new InvalidOperationException($"Spectator group {i + 1} has no ground.");
                    point.y = ground + .03f;

                    var face = (-sign * gate.right - gate.forward * (.48f + .11f * (i % 4))).normalized;
                    float height = groups[i, 3];
                    float half = height * atlasRegion.width / atlasRegion.height / 2f;
                    var mesh = new Mesh {
                        vertices = new[] { new Vector3(-half, 0, 0), new Vector3(half, 0, 0),
                                           new Vector3(-half, height, 0), new Vector3(half, height, 0) },
                        uv = new[] { new Vector2(atlasRegion.xMin, atlasRegion.yMin), new Vector2(atlasRegion.xMax, atlasRegion.yMin),
                                     new Vector2(atlasRegion.xMin, atlasRegion.yMax), new Vector2(atlasRegion.xMax, atlasRegion.yMax) },
                        triangles = new[] { 0, 2, 1, 1, 2, 3 },
                        normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up }
                    };
                    var atlas = groups[i, 2] < 3 ? firstAtlas : secondAtlas;
                    atlas.Add(new CombineInstance {
                        mesh = mesh,
                        transform = people.transform.worldToLocalMatrix *
                            Matrix4x4.TRS(point, Quaternion.LookRotation(-face), Vector3.one)
                    });
                }
            }
        }

        static void SaveSpectators(Transform parent, string atlas, List<CombineInstance> groups)
        {
            string name = "Start Spectators " + atlas;
            string path = "Assets/Locations/Goodwood/" + name;
            var mesh = new Mesh { name = name };
            mesh.CombineMeshes(groups.ToArray());
            foreach (var group in groups) Object.DestroyImmediate(group.mesh);
            var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(path + ".asset");
            if (savedMesh)
            {
                EditorUtility.CopySerialized(mesh, savedMesh);
                Object.DestroyImmediate(mesh);
            }
            else
            {
                savedMesh = mesh;
                AssetDatabase.CreateAsset(savedMesh, path + ".asset");
            }

            var material = AssetDatabase.LoadAssetAtPath<Material>(path + ".mat");
            if (!material)
            {
                material = new Material(Shader.Find("Perrinn424/GoodwoodFoliage")) {
                    mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(path + ".tga")
                };
                AssetDatabase.CreateAsset(material, path + ".mat");
            }
            var spectators = new GameObject(name);
            spectators.transform.SetParent(parent, false);
            spectators.AddComponent<MeshFilter>().sharedMesh = savedMesh;
            var renderer = spectators.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
    }
}
