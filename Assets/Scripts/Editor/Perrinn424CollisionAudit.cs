using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Perrinn424.EditorTools
{
    /// <summary>Read-only measurements in car-local metres for reviewing the physical boundary.</summary>
    public static class Perrinn424CollisionAudit
    {
        [Serializable]
        public class Part
        {
            public string path;
            public string asset;
            public string kind;
            public bool active;
            public bool trigger;
            public Vector3 min;
            public Vector3 max;
            public Vector3[] vertices;
        }

        [Serializable]
        public class Report
        {
            public string prefab;
            public List<Part> parts = new List<Part>();
        }

        [MenuItem("PERRINN 424/Development/Car/Collisions/Audit boundary", priority = 180)]
        public static void Export()
        {
            const string prefab = "Assets/424 Setups/PERRINN 424 Nordschleife.prefab";
            string output = Environment.GetEnvironmentVariable("DRIVE424_COLLISION_AUDIT");
            if (string.IsNullOrEmpty(output))
                output = Path.Combine("Temp", "drive424-collision-audit.json");
            var root = PrefabUtility.LoadPrefabContents(prefab);
            try
            {
                var report = new Report { prefab = prefab };
                foreach (var collider in root.GetComponentsInChildren<MeshCollider>(true))
                {
                    if (collider.sharedMesh == null) continue;
                    var part = Measure(root.transform, collider.transform, collider.sharedMesh, "MeshCollider");
                    part.active &= collider.enabled;
                    part.trigger = collider.isTrigger;
                    report.parts.Add(part);
                }
                foreach (var collider in root.GetComponentsInChildren<BoxCollider>(true))
                {
                    var points = new Vector3[8];
                    for (int i = 0; i < 8; i++)
                        points[i] = collider.center + Vector3.Scale(collider.size * .5f,
                            new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var part = Measure(root.transform, collider.transform, points, "BoxCollider");
                    part.active &= collider.enabled;
                    part.trigger = collider.isTrigger;
                    report.parts.Add(part);
                }
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (filter.sharedMesh == null || renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    report.parts.Add(Measure(root.transform, filter.transform, filter.sharedMesh, "MeshRenderer"));
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
                File.WriteAllText(output, JsonUtility.ToJson(report));
                Debug.Log("Collision boundary audit: " + Path.GetFullPath(output));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static Part Measure(Transform root, Transform transform, Mesh mesh, string kind)
        {
            var result = Measure(root, transform, mesh.vertices, kind);
            result.asset = AssetDatabase.GetAssetPath(mesh);
            return result;
        }

        static Part Measure(Transform root, Transform transform, Vector3[] vertices, string kind)
        {
            var matrix = root.worldToLocalMatrix * transform.localToWorldMatrix;
            var points = new Vector3[vertices.Length];
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = matrix.MultiplyPoint3x4(vertices[i]);
                min = Vector3.Min(min, points[i]);
                max = Vector3.Max(max, points[i]);
            }
            return new Part
            {
                path = AnimationUtility.CalculateTransformPath(transform, root),
                kind = kind,
                active = transform.gameObject.activeInHierarchy,
                min = min,
                max = max,
                vertices = points
            };
        }
    }
}
