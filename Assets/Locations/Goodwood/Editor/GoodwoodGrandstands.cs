using System;
using System.Collections.Generic;
using System.Linq;
using Perrinn424.AutopilotSystem;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Perrinn424
{
    static class GoodwoodGrandstands
    {
        const string Folder = "Assets/Locations/Goodwood/";
        internal const string Name = "Occupied grandstands";

        // Distance along the recorded route, signed setback, width, rows and roof.
        static readonly (string Name, float Station, float Setback, float Width, int Rows, bool Roof)[] Sites = {
            ("Start left", 24, -26, 29, 7, true),
            ("Start right", 54, 24, 34, 8, true),
            ("Turn one spectators", 172, -22, 28, 6, true),
            ("House approach left", 397, -21, 24, 6, true),
            ("House approach right", 412, 25, 42, 9, true),
            ("House straight", 463, -25, 40, 7, true),
            ("Main bridge left", 552, -26, 37, 8, true),
            ("Main bridge right", 550, 26, 45, 10, true),
            ("Upper braking zone", 803, 24, 37, 8, true),
            ("Upper corner", 888, -24, 34, 8, true),
            ("Woodland entrance", 1510, 24, 29, 7, false),
            ("Turn one outer entry", 200, -18, 27, 6, true),
            ("Turn one outer bend", 233, -19, 30, 7, true),
            ("Turn one outer exit", 269, -22, 32, 7, true),
            ("Second bridge exit", 646, 23, 42, 9, true),
            ("Left-hander approach", 744, -24, 39, 8, true),
            ("Left-hander exit first", 927, 22, 30, 8, true),
            ("Left-hander exit second", 964, 22, 33, 8, true),
            ("Flint Wall approach", 1010, 23, 39, 8, true),
            ("Flint Wall lower straight", 1057, 27, 37, 7, true)
        };

        internal static GameObject Add(Transform track, RecordedLap lap)
        {
            var root = new GameObject(Name);
            root.transform.SetParent(track, false);
            var distances = GoodwoodWoodland.LapDistances(lap);
            var road = track.Find("GunnarRoad").GetComponent<MeshCollider>();
            var hay = track.Find("GunnarHay").GetComponent<MeshCollider>();
            var house = track.Find("GunnarHouse").GetComponent<MeshCollider>();
            var wall = track.Find("GunnarFlint").GetComponent<MeshCollider>();
            var terrain = track.GetComponentsInChildren<MeshCollider>().Where(collider =>
                collider.sharedMaterial && collider.sharedMaterial.name == "Grass").ToArray();
            var blockers = new[] { road, hay, house, wall };
            var materials = new[] {
                Paint("Frame", new Color(.47f, .49f, .50f)),
                Paint("Deck", new Color(.32f, .35f, .36f)),
                Paint("Canvas", new Color(.93f, .91f, .81f)),
                Paint("Side panels", new Color(.79f, .78f, .70f)),
                AssetDatabase.LoadAssetAtPath<Material>(Folder + "Start Spectators C.mat"),
                AssetDatabase.LoadAssetAtPath<Material>(Folder + "Start Spectators B.mat")
            };
            if (materials.Any(material => !material)) throw new InvalidOperationException("Missing grandstand materials.");
            Physics.SyncTransforms();

            foreach (var site in Sites)
            {
                int index = GoodwoodWoodland.SampleAt(distances, site.Station);
                Vector3 centre = lap[index].position;
                var along = Vector3.ProjectOnPlane(
                    lap[GoodwoodWoodland.SampleAt(distances, site.Station + site.Width / 2)].position -
                    lap[GoodwoodWoodland.SampleAt(distances, site.Station - site.Width / 2)].position, Vector3.up).normalized;
                var back = Vector3.Cross(Vector3.up, along) * Mathf.Sign(site.Setback);
                var rotation = Quaternion.LookRotation(back);
                float depth = 1.35f + site.Rows * .76f;
                Vector3 origin = default;
                float support = 0;
                bool placed = false;
                for (float setback = Mathf.Abs(site.Setback); setback <= Mathf.Abs(site.Setback) + 34; setback += 2)
                {
                    var front = centre + back * setback;
                    var heights = new List<float>();
                    bool clear = true;
                    for (float x = -site.Width / 2; x <= site.Width / 2; x += site.Width / 8)
                    for (int row = 0; row <= 2; row++)
                    {
                        var point = front + rotation * new Vector3(x, 0, row * depth / 2);
                        var ray = new Ray(point + Vector3.up * 30, Vector3.down);
                        if (blockers.Any(blocker => blocker.Raycast(ray, out _, 60))) { clear = false; continue; }
                        float height = float.NegativeInfinity;
                        foreach (var surface in terrain)
                            if (surface.Raycast(ray, out var hit, 60)) height = Mathf.Max(height, hit.point.y);
                        if (float.IsFinite(height)) heights.Add(height);
                        else clear = false;
                    }
                    if (!clear || heights.Max() - heights.Min() > 6) continue;
                    origin = new Vector3(front.x, heights.Max(), front.z);
                    support = heights.Max() - heights.Min() + .25f;
                    placed = true;
                    break;
                }
                if (!placed) throw new InvalidOperationException($"Could not fit the {site.Name} grandstand on clear ground.");

                var stand = new GameObject(site.Name);
                stand.transform.SetParent(root.transform, false);
                stand.transform.SetPositionAndRotation(origin, rotation);
                int groups = Build(stand.transform, site.Width, site.Rows, site.Roof, support, materials, (int)site.Station);
                Debug.Log($"Goodwood grandstands: {site.Name}, {groups} occupied groups at {origin}.");
            }
            return root;
        }

        static Material Paint(string name, Color color)
        {
            string path = Folder + "Grandstand " + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material) return material;
            material = new Material(Shader.Find("Standard")) { name = "Grandstand " + name, color = color };
            material.SetFloat("_Glossiness", .16f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static int Build(Transform stand, float width, int rows, bool roof, float support, Material[] materials, int seed)
        {
            var geometry = new StandMesh();
            var random = new Random(seed);
            const float rowDepth = .76f;
            const float rise = .40f;
            const float front = .95f;
            float deckHeight = front + rows * rise;
            float depth = 1.35f + rows * rowDepth;
            float half = width / 2;
            float roofHeight = deckHeight + 2.55f;
            int bays = Mathf.Max(3, Mathf.RoundToInt(width / 6.4f));
            float bayWidth = width / bays;
            int people = 0;

            geometry.Box(0, new Vector3(0, .44f - support / 2, .43f), new Vector3(width, .88f + support, .74f));
            geometry.Box(1, new Vector3(0, .93f, .5f), new Vector3(width, .13f, 1.05f));
            geometry.Box(0, new Vector3(0, deckHeight - .08f, depth - .35f), new Vector3(width, .32f, .2f));
            geometry.Box(0, new Vector3(0, 1.72f, .1f), new Vector3(width, .055f, .07f));

            for (int bay = 0; bay <= bays; bay++)
            {
                float x = -half + bay * bayWidth;
                geometry.Box(0, new Vector3(x, 1.29f, .12f), new Vector3(.065f, .86f, .065f));
                geometry.Box(0, new Vector3(x, (deckHeight - support) / 2, depth - .39f),
                    new Vector3(.15f, deckHeight + support, .17f));
                if (!roof) continue;
                geometry.Box(0, new Vector3(x, (roofHeight - support) / 2, .18f),
                    new Vector3(.095f, roofHeight + support, .12f));
                geometry.Box(0, new Vector3(x, roofHeight - .16f, depth / 2), new Vector3(.12f, .17f, depth + .8f));
                geometry.Box(0, new Vector3(x, (roofHeight + deckHeight) / 2, depth - .28f),
                    new Vector3(.13f, roofHeight - deckHeight, .13f));
            }

            if (roof)
            {
                geometry.Box(2, new Vector3(0, roofHeight, depth / 2), new Vector3(width + .9f, .12f, depth + 1.05f),
                    Quaternion.Euler(3.5f, 0, 0));
                geometry.Box(2, new Vector3(0, roofHeight + .22f, -.48f), new Vector3(width + .9f, .31f, .085f));
            }

            for (int row = 0; row < rows; row++)
            {
                float y = front + row * rise;
                float z = 1.08f + (row + .5f) * rowDepth;
                geometry.Box(1, new Vector3(0, y - .19f, z), new Vector3(width - .12f, .38f, rowDepth + .03f));
                for (int side = -1; side <= 1; side += 2)
                    geometry.Box(3, new Vector3(side * (half - .05f), (y - support) / 2, z),
                        new Vector3(.15f, y + support, rowDepth + .025f));

                for (int bay = 0; bay < bays; bay++)
                {
                    float start = -half + bay * bayWidth + .58f;
                    float end = start + bayWidth - 1.18f;
                    geometry.Box(0, new Vector3((start + end) / 2, y + .32f, z + .23f),
                        new Vector3(end - start, .10f, .24f));
                    for (float x = start + .42f; x < end - .20f; x += 1.02f)
                    {
                        if (random.NextDouble() < .12) continue;
                        int variant = random.Next(5);
                        float height = (float)(1.03 + random.NextDouble() * .27);
                        float jitter = (float)(random.NextDouble() * .19 - .095);
                        geometry.Spectators(new Vector3(x + jitter, y + .24f, z + .03f), height, variant);
                        people++;
                    }
                }
            }

            var mesh = geometry.Create(stand.name);
            string path = Folder + "Grandstand " + stand.name + ".asset";
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved)
            {
                EditorUtility.CopySerialized(mesh, saved);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            else
            {
                saved = mesh;
                AssetDatabase.CreateAsset(saved, path);
            }
            stand.gameObject.AddComponent<MeshFilter>().sharedMesh = saved;
            var renderer = stand.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            return people;
        }

        sealed class StandMesh
        {
            readonly List<Vector3> vertices = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int>[] faces = Enumerable.Range(0, 6).Select(_ => new List<int>()).ToArray();
            static readonly Rect[] Regions = {
                Rect.MinMaxRect(.003f, .026f, .25f, .50f), Rect.MinMaxRect(.252f, .026f, .575f, .50f),
                Rect.MinMaxRect(.576f, .026f, .802f, .50f), Rect.MinMaxRect(.008f, .027f, .335f, .49f),
                Rect.MinMaxRect(.417f, .027f, .758f, .49f)
            };

            internal void Box(int material, Vector3 centre, Vector3 size, Quaternion? angle = null)
            {
                var rotation = angle ?? Quaternion.identity;
                for (int axis = 0; axis < 3; axis++)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var normal = Vector3.zero;
                    normal[axis] = sign;
                    var x = Vector3.zero;
                    x[(axis + 1) % 3] = size[(axis + 1) % 3] / 2;
                    var y = Vector3.zero;
                    y[(axis + 2) % 3] = sign * size[(axis + 2) % 3] / 2;
                    var face = centre + rotation * (normal * size[axis] / 2);
                    x = rotation * x;
                    y = rotation * y;
                    Quad(material, face - x - y, face + x - y, face - x + y, face + x + y,
                        rotation * normal, new Rect(0, 0, 1, 1));
                }
            }

            internal void Spectators(Vector3 basePosition, float height, int variant)
            {
                var region = Regions[variant];
                var right = Vector3.right * Mathf.Min(.54f, height * region.width / region.height * .6f);
                var up = Vector3.up * height;
                Quad(variant < 3 ? 4 : 5, basePosition + right, basePosition - right,
                    basePosition + right + up, basePosition - right + up, Vector3.up, region);
            }

            void Quad(int material, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Rect region)
            {
                int index = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                for (int i = 0; i < 4; i++) normals.Add(normal);
                uv.Add(new Vector2(region.xMin, region.yMin)); uv.Add(new Vector2(region.xMax, region.yMin));
                uv.Add(new Vector2(region.xMin, region.yMax)); uv.Add(new Vector2(region.xMax, region.yMax));
                faces[material].AddRange(new[] { index, index + 1, index + 2, index + 2, index + 1, index + 3 });
            }

            internal Mesh Create(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uv);
                mesh.subMeshCount = faces.Length;
                for (int i = 0; i < faces.Length; i++) mesh.SetTriangles(faces[i], i);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
