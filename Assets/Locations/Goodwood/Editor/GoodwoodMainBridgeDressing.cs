using System;
using System.Collections.Generic;
using System.Linq;
using Perrinn424.AutopilotSystem;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Perrinn424
{
    static class GoodwoodMainBridgeDressing
    {
        const string Folder = "Assets/Locations/Goodwood/Main Bridge/";
        const string Artwork = Folder + "Goodwood fascia artwork.png";

        internal static GameObject Add(Transform track, Transform bridge, RecordedLap lap)
        {
            var dressing = new GameObject("Second bridge branding and flags").transform;
            dressing.SetParent(bridge, false);
            AddSign(dressing, bridge.Find("Front fascia"));
            AddFlags(track, dressing, lap);
            return dressing.gameObject;
        }

        static void AddSign(Transform parent, Transform fascia)
        {
            var sign = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(sign.GetComponent<Collider>());
            sign.name = "Goodwood Festival of Speed sign";
            sign.transform.SetParent(parent, false);
            sign.transform.localPosition = fascia.localPosition +
                new Vector3(0, .23f, -fascia.localScale.z / 2f - .015f);
            sign.transform.localScale = new Vector3(9.6f, 2.4f, 1);
            var material = GetOrCreateMaterial("Goodwood fascia lettering", "Unlit/Transparent", Color.white);
            material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Artwork);
            EditorUtility.SetDirty(material);
            var renderer = sign.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        internal static void AddFlags(Transform track, Transform parent, RecordedLap lap, bool replace = false)
        {
            var grass = track.GetComponentsInChildren<MeshCollider>()
                .Where(collider => collider.sharedMaterial && collider.sharedMaterial.name == "Grass").ToArray();
            var hay = track.Find("GunnarHay").GetComponent<MeshCollider>();
            var road = track.Find("GunnarRoad").GetComponent<MeshCollider>();
            var house = track.Find("GunnarHouse").GetComponent<MeshCollider>();
            var distances = GoodwoodWoodland.LapDistances(lap);
            int extensionCount = 0;
            var vertices = new List<Vector3>();
            var poles = new List<int>();
            var flags = new List<int>();
            var colouredFlags = new List<int>();
            Physics.SyncTransforms();

            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 8; i++)
                {
                    float distance = -38f + i * 4.6f;
                    Vector3 ground = FindGround(parent.TransformPoint(0, 0, distance), parent.right * side);
                    Vector3 foot = parent.InverseTransformPoint(ground);
                    float height = Mathf.Lerp(10.8f, 9.3f, i / 7f);
                    AddPole(foot, height);
                    AddFlag(foot + Vector3.up * (height - .12f), i, i == 0 ? colouredFlags : flags);
                }
                // Follow the actual curve from the open approach to the existing bridge rows.
                int flag = 0;
                for (float station = 348f; station <= 553f; station += 4.8f, flag++)
                {
                    int index = GoodwoodWoodland.SampleAt(distances, station);
                    Vector3 centre = lap[index].position;
                    var forward = Vector3.ProjectOnPlane(lap[index + 7].position - lap[index - 7].position,
                        Vector3.up).normalized;
                    Vector3 ground = FindGround(centre, Vector3.Cross(Vector3.up, forward) * side);
                    Vector3 foot = parent.InverseTransformPoint(ground);
                    float height = 10.2f + .55f * Mathf.Sin(flag * .59f);
                    AddPole(foot, height);
                    AddFlag(foot + Vector3.up * (height - .12f), flag + 8, flag % 10 == 0 ? colouredFlags : flags);
                    extensionCount++;
                }
            }
            Debug.Log($"Goodwood bridge approach: {extensionCount + 16} flags.");

            var mesh = new Mesh { name = "Second bridge flag rows" };
            mesh.SetVertices(vertices);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(poles, 0);
            mesh.SetTriangles(flags, 1);
            mesh.SetTriangles(colouredFlags, 2);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            string path = Folder + "Second Bridge Flags.asset";
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved)
            {
                EditorUtility.CopySerialized(mesh, saved);
                Object.DestroyImmediate(mesh);
            }
            else
            {
                saved = mesh;
                AssetDatabase.CreateAsset(saved, path);
            }
            if (replace) return;
            var rows = new GameObject("Second bridge flag rows");
            rows.transform.SetParent(parent, false);
            rows.AddComponent<MeshFilter>().sharedMesh = saved;
            var renderer = rows.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] {
                GetOrCreateMaterial("Flagpole aluminium", "Standard", new Color(.71f, .72f, .71f)),
                GetOrCreateMaterial("Ivory flag cloth", "Standard", new Color(.95f, .94f, .89f)),
                GetOrCreateMaterial("Blue flag cloth", "Standard", new Color(.16f, .29f, .40f))
            };
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            Vector3 FindGround(Vector3 centre, Vector3 outward)
            {
                float edge = 0;
                for (float across = 0; across <= 22f; across += .25f)
                {
                    var point = centre + outward * across;
                    if (hay.Raycast(Down(point), out _, 60f))
                        edge = across;
                }
                for (float across = Mathf.Max(11f, edge + 2.1f); across <= 36f; across += .5f)
                {
                    var point = centre + outward * across;
                    var ray = Down(point);
                    if (hay.Raycast(ray, out _, 60f) || road.Raycast(ray, out _, 60f) || house.Raycast(ray, out _, 60f))
                        continue;
                    float y = float.NegativeInfinity;
                    foreach (var surface in grass)
                        if (surface.Raycast(ray, out var hit, 60f)) y = Mathf.Max(y, hit.point.y);
                    if (float.IsFinite(y)) return new Vector3(point.x, y - .08f, point.z);
                }
                throw new InvalidOperationException($"No ground for second bridge flag near {centre}.");
            }

            void AddPole(Vector3 foot, float height)
            {
                const int sides = 6;
                int first = vertices.Count;
                for (int face = 0; face < sides; face++)
                {
                    float angle = face * 2 * Mathf.PI / sides;
                    var rim = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * .048f;
                    vertices.Add(foot + rim);
                    vertices.Add(foot + rim + Vector3.up * height);
                }
                for (int face = 0; face < sides; face++)
                {
                    int current = first + face * 2;
                    int next = first + (face + 1) % sides * 2;
                    Quad(poles, current, current + 1, next, next + 1);
                }
            }

            void AddFlag(Vector3 top, int index, List<int> triangles)
            {
                const int segments = 7;
                var wind = new Vector3(-.78f, 0, .63f).normalized;
                var crosswind = Vector3.Cross(Vector3.up, wind);
                int first = vertices.Count;
                for (int segment = 0; segment <= segments; segment++)
                {
                    float t = (float)segment / segments;
                    var curve = crosswind * (.17f * t * Mathf.Sin(t * 8f + index * .65f));
                    var edge = top + wind * (2.25f * t) + curve + Vector3.down * (.18f * t);
                    vertices.Add(edge);
                    vertices.Add(edge + Vector3.down * Mathf.Lerp(.91f, .64f, t));
                }
                for (int segment = 0; segment < segments; segment++)
                {
                    int edge = first + segment * 2;
                    Quad(triangles, edge, edge + 1, edge + 2, edge + 3);
                }
                // Duplicate the vertices so each side has its own lighting normals.
                int reverse = vertices.Count;
                for (int vertex = 0; vertex < 2 * (segments + 1); vertex++)
                    vertices.Add(vertices[first + vertex]);
                for (int segment = 0; segment < segments; segment++)
                {
                    int edge = reverse + segment * 2;
                    Quad(triangles, edge + 1, edge, edge + 3, edge + 2);
                }
            }
        }

        static Ray Down(Vector3 point) => new Ray(point + Vector3.up * 30, Vector3.down);

        static void Quad(List<int> indices, int a, int b, int c, int d)
        {
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
            indices.Add(c);
            indices.Add(b);
            indices.Add(d);
        }

        static Material GetOrCreateMaterial(string name, string shader, Color color)
        {
            string path = Folder + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material) return material;
            material = new Material(Shader.Find(shader)) { name = name, color = color };
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .16f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
    }
}
