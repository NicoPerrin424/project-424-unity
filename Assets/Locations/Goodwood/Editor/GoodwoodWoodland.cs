using System;
using System.Collections.Generic;
using System.Linq;
using Perrinn424.AutopilotSystem;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace Perrinn424
{
    static class GoodwoodWoodland
    {
        const string Directory = "Assets/Locations/Goodwood/";
        internal const string Name = "Upper hill woodland";

        // The onboard shows isolated crowns on the open approach, denser woods at the wall,
        // a break by the spectator area, and a close canopy climbing to the finish.
        static readonly (string Name, float From, float To, float Spacing, float Left, float Right, int Rows)[] Stands = {
            ("Upper approach", 990, 1150, 23, 21, 16, 1),
            ("Flint wall approach", 1150, 1350, 10, 11, 8, 2),
            ("Upper bend", 1350, 1490, 13, 9, 14, 2),
            ("Woodland entrance", 1490, 1590, 13, 8, 18, 2),
            ("Finish canopy", 1590, 1770, 8, 6, 6, 2),
            ("Finish straight", 1770, 1891, 10, 10, 10, 2)
        };

        // Surveyed cross-sections of GunnarRoad beyond the last recorded sample.
        static readonly Vector3[] Runout = {
            new Vector3(53.4f, 93.1f, 1711), new Vector3(21f, 95.2f, 1800),
            new Vector3(-15.2f, 96.8f, 1900), new Vector3(-48.8f, 98.7f, 1990),
            new Vector3(-85.4f, 100.5f, 2080), new Vector3(-123.1f, 103.2f, 2170),
            new Vector3(-143.5f, 105.2f, 2220), new Vector3(-149f, 107.8f, 2255),
            new Vector3(-148.2f, 109.4f, 2275), new Vector3(-149f, 111f, 2295),
            new Vector3(-148f, 113.2f, 2320), new Vector3(-143f, 114.2f, 2338)
        };

        internal static GameObject Add(Transform track, RecordedLap lap)
        {
            var road = track.Find("GunnarRoad").GetComponent<MeshCollider>();
            var hay = track.Find("GunnarHay").GetComponent<MeshCollider>();
            var wall = track.Find("GunnarFlint").GetComponent<MeshCollider>();
            var grass = track.GetComponentsInChildren<MeshCollider>().Where(collider =>
                collider.sharedMaterial && collider.sharedMaterial.name == "Grass").ToArray();
            var material = AssetDatabase.LoadAssetAtPath<Material>(Directory + "Start Broadleaf.mat");
            if (!material) throw new InvalidOperationException("Missing the Goodwood broadleaf material.");

            var woodland = new GameObject(Name);
            woodland.transform.SetParent(track, false);
            var clearance = new GoodwoodTreeClearance(
                track.Find("GunnarRoadVisual").GetComponent<MeshFilter>(), road, woodland.transform);
            var distance = LapDistances(lap);
            var random = new Random(24619);
            var house = track.Find("GunnarHouse").GetComponent<MeshCollider>();
            var grandstands = track.Find(GoodwoodGrandstands.Name);
            var stands = grandstands ? grandstands.GetComponentsInChildren<MeshFilter>() : Array.Empty<MeshFilter>();
            Physics.SyncTransforms();

            float runoutLength = 0;
            for (int i = 1; i < Runout.Length; i++)
                runoutLength += Vector3.Distance(Runout[i - 1], Runout[i]);

            foreach (var stand in Stands) AddStand(stand);
            AddStand(("Start canopy", 2, 164, 11, 7, 7, 1), start: true);
            AddStand(("Runout woodland 1", 9, 222, 10, 8, 8, 3), runout: true);
            AddStand(("Runout woodland 2", 222, 442, 10, 8, 8, 3), runout: true);
            AddStand(("Runout woodland 3", 442, runoutLength + 3, 10, 8, 8, 3), runout: true);
            AddStand(("House straight trees", 291, 560, 18, 16, 17, 2), roadside: true);
            AddStand(("Second bridge exit trees", 607, 758, 12, 10, 33, 2), roadside: true);
            AddStand(("Left-hander trees", 758, 995, 14, 18, 15, 2), roadside: true);
            return woodland;

            void AddStand((string Name, float From, float To, float Spacing, float Left, float Right, int Rows) stand,
                bool start = false, bool runout = false, bool roadside = false)
            {
                var trees = new List<CombineInstance>();
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int row = 0; row < stand.Rows; row++)
                    {
                        float spacing = stand.Spacing * (row == 0 ? 1 : 1.35f);
                        for (float station = stand.From + (side > 0 ? spacing * .4f : 0) + row * spacing * .55f;
                             station < stand.To; station += spacing)
                        {
                            float along = Mathf.Clamp(station + Range(-spacing * .29f, spacing * .29f), stand.From, stand.To);
                            // Stagger gaps on opposite banks to let sun reach the road.
                            if (row == 0 && ((side < 0 && along > 1684 && along < 1698) ||
                                (side > 0 && along > 1768 && along < 1786) ||
                                (side < 0 && along > 1826 && along < 1844)) && !runout) continue;
                            if (roadside && side > 0 && along > 607 && along < 668) continue;
                            int index = SampleAt(distance, along);
                            Vector3 centre = lap[index].position;
                            Vector3 heading = Vector3.ProjectOnPlane(lap[Mathf.Min(index + 8, lap.Count - 1)].position -
                                lap[Mathf.Max(index - 8, 0)].position, Vector3.up).normalized;
                            if (runout) RunoutFrame(along, out centre, out heading);
                            var outward = Vector3.Cross(Vector3.up, heading) * side;
                            float setback = (side < 0 ? stand.Left : stand.Right) + Range(0, 2.6f) +
                                (row == 0 ? 0 : row * Range(10, runout ? 16 : 17));
                            // Leave room around the finish gantry and keep its face visible uphill.
                            if (!runout && along > 1820) setback = Mathf.Max(setback, 14f);
                            if (!FindGround(centre, outward, setback, out var foot)) continue;

                            if (roadside && (house.Raycast(Down(foot), out _, 66) || stands.Any(stand =>
                            {
                                var local = stand.transform.InverseTransformPoint(foot);
                                var bounds = stand.sharedMesh.bounds;
                                bounds.Expand(new Vector3(9, 0, 9));
                                local.y = bounds.center.y;
                                return bounds.Contains(local);
                            }))) continue;

                            bool enclosed = (start || runout || stand.From >= 1590) && row == 0;
                            float height = enclosed ? Range(19, 25) : Range(12, 23);
                            float width = enclosed ? Range(16, 22) : Range(12, 21);
                            var mesh = GoodwoodStartTrees.TreeMesh(height, width, random.Next(3));
                            var rotation = Quaternion.Euler(0, Range(0, 60), 0);
                            if (enclosed && (!runout && along < 1770 || runout && along > 30))
                            {
                                var vertices = mesh.vertices;
                                var lean = Quaternion.Inverse(rotation) * -outward * Range(1.2f, 2.8f);
                                for (int i = 0; i < vertices.Length; i++)
                                    if (vertices[i].y > 0) vertices[i] += lean;
                                mesh.vertices = vertices;
                            }
                            trees.Add(new CombineInstance {
                                mesh = mesh,
                                transform = woodland.transform.worldToLocalMatrix * Matrix4x4.TRS(foot, rotation, Vector3.one)
                            });
                        }
                    }
                }
                if (trees.Count == 0) throw new InvalidOperationException($"No ground found for {stand.Name} trees.");
                SaveStand(woodland.transform, stand.Name, trees, material, clearance);
                Debug.Log($"Goodwood woodland: {stand.Name}, {trees.Count} trees.");
            }
            float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

            bool FindGround(Vector3 centre, Vector3 outward, float setback, out Vector3 foot)
            {
                float barrier = 0;
                for (float offset = 0; offset <= 18; offset += .5f)
                {
                    var ray = Down(centre + outward * offset);
                    if (road.Raycast(ray, out _, 66) || hay.Raycast(ray, out _, 66) || wall.Raycast(ray, out _, 66))
                        barrier = offset;
                }
                float nearest = Mathf.Max(setback, barrier + 1.45f);
                for (float offset = nearest; offset < nearest + 8f; offset += .75f)
                {
                    var point = centre + outward * offset;
                    var ray = Down(point);
                    if (road.Raycast(ray, out _, 66) || hay.Raycast(ray, out _, 66) || wall.Raycast(ray, out _, 66))
                        continue;
                    float highest = float.NegativeInfinity;
                    foreach (var surface in grass)
                        if (surface.Raycast(ray, out var hit, 66)) highest = Mathf.Max(highest, hit.point.y);
                    if (!float.IsFinite(highest) || Mathf.Abs(highest - centre.y) > 16f) continue;
                    foot = new Vector3(point.x, highest - .12f, point.z);
                    return true;
                }
                foot = default;
                return false;
            }
        }

        internal static void RunoutFrame(float distance, out Vector3 centre, out Vector3 heading)
        {
            for (int i = 1; i < Runout.Length; i++)
            {
                Vector3 delta = Runout[i] - Runout[i - 1];
                if (distance <= delta.magnitude || i == Runout.Length - 1)
                {
                    heading = Vector3.ProjectOnPlane(delta, Vector3.up).normalized;
                    centre = Runout[i - 1] + delta * Mathf.Clamp01(distance / delta.magnitude);
                    return;
                }
                distance -= delta.magnitude;
            }
            throw new InvalidOperationException("The Goodwood runout needs at least two road sections.");
        }

        static Ray Down(Vector3 point) => new Ray(point + Vector3.up * 33, Vector3.down);

        internal static float[] LapDistances(RecordedLap lap)
        {
            var distance = new float[lap.Count];
            for (int i = 1; i < lap.Count; i++)
                distance[i] = distance[i - 1] + Vector3.Distance(lap[i - 1].position, lap[i].position);
            return distance;
        }

        internal static int SampleAt(float[] distance, float station)
        {
            int index = Array.BinarySearch(distance, station);
            return Mathf.Min(index < 0 ? ~index : index, distance.Length - 1);
        }

        static void SaveStand(Transform woodland, string name, List<CombineInstance> trees, Material material,
            GoodwoodTreeClearance clearance)
        {
            var mesh = new Mesh { name = name };
            mesh.CombineMeshes(trees.ToArray());
            clearance.Trim(mesh);
            foreach (var tree in trees) Object.DestroyImmediate(tree.mesh);
            string path = Directory + "Woodland " + name + ".asset";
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

            var group = new GameObject(name);
            group.transform.SetParent(woodland, false);
            group.AddComponent<MeshFilter>().sharedMesh = saved;
            var renderer = group.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.TwoSided;
        }
    }
}
