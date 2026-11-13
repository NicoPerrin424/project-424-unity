using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Perrinn424
{
    static class GoodwoodMainBridge
    {
        const string AssetFolder = "Assets/Locations/Goodwood/Main Bridge";

        internal static GameObject Add(Transform track)
        {
            if (!AssetDatabase.IsValidFolder(AssetFolder))
                AssetDatabase.CreateFolder("Assets/Locations/Goodwood", "Main Bridge");
            var road = track.Find("GunnarRoad").GetComponent<MeshCollider>();
            var hay = track.Find("GunnarHay").GetComponent<MeshCollider>();
            var grass = track.GetComponentsInChildren<MeshCollider>().Where(c =>
                c.sharedMaterial && c.sharedMaterial.name == "Grass").ToArray();
            Physics.SyncTransforms();

            var heading = new Vector3(.754f, 0, .657f).normalized;
            var right = Vector3.Cross(Vector3.up, heading);
            var origin = RoadCentre(new Vector3(83.6f, 11f, 554f));
            var bridge = new GameObject("Goodwood Main Bridge");
            bridge.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(heading));
            bridge.transform.SetParent(track, true);
            var span = bridge.transform;
            const float depth = 5.5f;
            float leftBale = 0, rightBale = 0, highestRoad = float.NegativeInfinity;
            for (float along = -depth / 2; along <= depth / 2; along += .25f)
            {
                for (float across = -17; across <= 17; across += .25f)
                {
                    Vector3 point = span.TransformPoint(across, 0, along);
                    if (Cast(hay, point, out _))
                    {
                        if (across < 0) leftBale = Mathf.Min(across, leftBale);
                        else rightBale = Mathf.Max(across, rightBale);
                    }
                    if (Cast(road, point, out var hit)) highestRoad = Mathf.Max(highestRoad, hit.point.y);
                }
            }
            if (leftBale == 0 || rightBale == 0 || !float.IsFinite(highestRoad))
                throw new InvalidOperationException("Could not locate both straw walls and the asphalt at the bridge.");
            float leftEdge = leftBale - .75f;
            float rightEdge = rightBale + .75f;
            float underside = highestRoad - origin.y + 5.25f;
            float roof = underside + 2.65f;

            var offWhite = Paint("Off-white bridge cladding", new Color(.9f, .90f, .88f));
            var paleGrey = Paint("Recessed deck structure", new Color(.36f, .39f, .40f));
            var trim = Paint("White fascia trim", new Color(.97f, .97f, .96f));
            var canopy = Paint("Service enclosure", new Color(.80f, .81f, .81f));
            float mid = (leftEdge + rightEdge) / 2f;
            float width = rightEdge - leftEdge;
            Box(span, "Bridge deck", new Vector3(mid, underside + .28f, 0), new Vector3(width + .1f, .56f, depth), paleGrey);
            Box(span, "Enclosed pedestrian span", new Vector3(mid, underside + 1.52f, 0), new Vector3(width, 2.18f, depth - .55f), canopy);
            Box(span, "Front fascia", new Vector3(mid, underside + 1.38f, -depth / 2 + .05f), new Vector3(width + .3f, 2.76f, .25f), offWhite);
            Box(span, "Rear fascia", new Vector3(mid, underside + 1.38f, depth / 2 - .05f), new Vector3(width + .3f, 2.76f, .25f), offWhite);
            Box(span, "Roof cap", new Vector3(mid, roof + .11f, 0), new Vector3(width + .4f, .20f, depth + .23f), trim);
            for (int side = -1; side <= 1; side += 2)
            {
                float inner = side < 0 ? leftEdge : rightEdge;
                float shoulder = inner + side * 3.1f;
                float outer = inner + side * 10.7f;
                float ground = Ground(outer);
                float foot = Mathf.Min(ground, Ground(inner + side * .6f)) - .12f;
                Prism(span, side < 0 ? "Left staircase enclosure" : "Right staircase enclosure", depth,
                    new[] { new Vector2(inner, foot), new Vector2(inner, roof), new Vector2(shoulder, roof - .45f),
                        new Vector2(outer, ground + 1.45f), new Vector2(outer, foot) }, offWhite);
                Box(span, "Portal edge", new Vector3(inner + side * .22f, (foot + roof) / 2, -depth / 2 - .015f),
                    new Vector3(.44f, roof - foot, .20f), trim);
            }

            return bridge;

            Vector3 RoadCentre(Vector3 guess)
            {
                float left = float.PositiveInfinity, rightEdgeAtPoint = float.NegativeInfinity;
                for (float across = -8; across <= 8; across += .1f)
                {
                    if (!Cast(road, guess + right * across, out _)) continue;
                    left = Mathf.Min(left, across);
                    rightEdgeAtPoint = Mathf.Max(rightEdgeAtPoint, across);
                }
                if (!float.IsFinite(left) || !Cast(road, guess + right * ((left + rightEdgeAtPoint) / 2), out var hit))
                    throw new InvalidOperationException($"Cannot locate the road at {guess}.");
                return hit.point;
            }

            float Ground(float across)
            {
                var point = span.TransformPoint(across, 0, 0);
                var heights = grass.Select(surface => Cast(surface, point, out var hit) ? hit.point.y : float.NegativeInfinity);
                float highest = heights.Max();
                if (!float.IsFinite(highest)) throw new InvalidOperationException($"No ground at {point}.");
                return highest - origin.y;
            }
        }

        static bool Cast(MeshCollider mesh, Vector3 point, out RaycastHit hit) =>
            mesh.Raycast(new Ray(point + Vector3.up * 20, Vector3.down), out hit, 40f);

        static Material Paint(string name, Color colour)
        {
            string path = AssetFolder + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material) return material;
            material = new Material(Shader.Find("Standard")) { name = name, color = colour };
            material.SetFloat("_Glossiness", .12f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static void Box(Transform parent, string name, Vector3 centre, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = centre;
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        static void Prism(Transform parent, string name, float depth, Vector2[] profile, Material material)
        {
            int n = profile.Length;
            var vertices = new Vector3[n * 2];
            var indices = new List<int>();
            if (profile[2].x < profile[1].x) Array.Reverse(profile);
            for (int i = 0; i < n; i++)
            {
                vertices[i] = new Vector3(profile[i].x, profile[i].y, -depth / 2);
                vertices[i + n] = new Vector3(profile[i].x, profile[i].y, depth / 2);
                if (i > 0 && i < n - 1) indices.AddRange(new[] { 0, i, i + 1, n, n + i + 1, n + i });
                int next = (i + 1) % n;
                indices.AddRange(new[] { i, i + n, next, next, i + n, next + n });
            }
            var mesh = new Mesh();
            mesh.vertices = indices.Select(i => vertices[i]).ToArray();
            mesh.triangles = Enumerable.Range(0, indices.Count).ToArray();
            mesh.RecalculateNormals();
            mesh.name = name;
            string path = AssetFolder + "/" + name + ".asset";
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
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = saved;
            part.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

    }
}
