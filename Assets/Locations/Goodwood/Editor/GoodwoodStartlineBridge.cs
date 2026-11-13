using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Perrinn424
{
    static class GoodwoodStartlineBridge
    {
        internal const string BridgeName = "Goodwood Startline Bridge";
        const string Folder = "Assets/Locations/Goodwood/Startline Bridge";

        internal static GameObject Add(Transform track)
        {
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder("Assets/Locations/Goodwood", "Startline Bridge");
            var road = track.Find("GunnarRoad").GetComponent<MeshCollider>();
            var hay = track.Find("GunnarHay").GetComponent<MeshCollider>();
            var grass = track.GetComponentsInChildren<MeshCollider>().Where(c =>
                c.sharedMaterial && c.sharedMaterial.name == "Grass").ToArray();
            Physics.SyncTransforms();

            var heading = new Vector3(-.98f, 0, .20f).normalized;
            var right = Vector3.Cross(Vector3.up, heading);
            var origin = RoadCentre(new Vector3(-5.5f, .6f, 233f));
            var bridge = new GameObject(BridgeName);
            bridge.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(heading));
            bridge.transform.SetParent(track, true);
            var span = bridge.transform;
            const float depth = 6.4f;
            float left = 0, rightBale = 0, highestRoad = float.NegativeInfinity;
            for (float along = -3.25f; along <= 3.25f; along += .25f)
            for (float across = -10; across <= 10; across += .25f)
            {
                Vector3 point = span.TransformPoint(across, 0, along);
                if (Cast(hay, point, out _))
                {
                    if (across < 0) left = Mathf.Min(across, left);
                    else rightBale = Mathf.Max(across, rightBale);
                }
                if (Cast(road, point, out var hit)) highestRoad = Mathf.Max(highestRoad, hit.point.y);
            }
            if (left == 0 || rightBale == 0 || !float.IsFinite(highestRoad))
                throw new InvalidOperationException("Missing road or bale edge.");
            float leftEdge = left - .65f;
            float rightEdge = rightBale + .65f;
            float mid = (leftEdge + rightEdge) / 2;
            float opening = rightEdge - leftEdge;
            float underside = highestRoad - origin.y + 4.9f;
            Debug.Log($"Startline Bridge at {origin}; clear opening {opening:F2} x {origin.y + underside - highestRoad:F2} m.");

            var dark = Paint("Steel deck", new Color(.18f, .19f, .18f));
            var stone = Paint("Fascia", new Color(.72f, .74f, .72f));
            var top = Paint("Top trim", new Color(.86f, .87f, .84f));
            var pale = Paint("Pale checker", new Color(.78f, .78f, .75f));
            var black = Paint("Dark checker", new Color(.08f, .085f, .08f));
            float deckWidth = opening + 7f;
            Box(span, "Deck", new Vector3(mid, underside + .29f, 0), new Vector3(deckWidth, .58f, depth), dark);
            Box(span, "Enclosed walkway", new Vector3(mid, underside + 1.52f, 0), new Vector3(deckWidth, 1.95f, depth - .24f), stone);
            Box(span, "Parapet cap", new Vector3(mid, underside + 2.52f, 0), new Vector3(deckWidth + .18f, .14f, depth + .12f), top);
            Box(span, "Lower fascia trim", new Vector3(mid, underside + .64f, -depth / 2 - .02f), new Vector3(deckWidth, .20f, .09f), top);
            for (int i = -2; i <= 2; i++)
                Box(span, "Cross beam", new Vector3(mid, underside + .10f, i * 1.32f),
                    new Vector3(deckWidth, .20f, .20f), dark);

            var checkerMaterials = new[] { pale, black };
            const float supportWidth = 1.8f;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = (side < 0 ? leftEdge : rightEdge) + side * supportWidth / 2;
                float foot = Ground(x) - .10f;
                Box(span, "Pier", new Vector3(x, (foot + underside) / 2, 0),
                    new Vector3(supportWidth, underside - foot, depth), dark);
                const int columns = 5, rows = 13;
                float cellX = supportWidth / columns;
                float cellY = (underside - foot) / rows;
                var checkerMesh = new Mesh { name = side < 0 ? "Left checker panel" : "Right checker panel" };
                var vertices = new List<Vector3>();
                var indices = new[] { new List<int>(), new List<int>() };
                float front = -depth / 2 - .023f;
                for (int row = 0; row < rows; row++)
                for (int col = 0; col < columns; col++)
                {
                    float u = x - supportWidth / 2 + col * cellX;
                    float v = foot + row * cellY;
                    int first = vertices.Count;
                    vertices.Add(new Vector3(u, v, front));
                    vertices.Add(new Vector3(u, v + cellY, front));
                    vertices.Add(new Vector3(u + cellX, v + cellY, front));
                    vertices.Add(new Vector3(u + cellX, v, front));
                    indices[(row + col) % 2].AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
                }
                checkerMesh.SetVertices(vertices);
                checkerMesh.subMeshCount = 2;
                for (int colour = 0; colour < indices.Length; colour++)
                    checkerMesh.SetTriangles(indices[colour], colour);
                checkerMesh.RecalculateNormals();
                var panel = new GameObject(checkerMesh.name);
                panel.transform.SetParent(span, false);
                panel.AddComponent<MeshFilter>().sharedMesh = SaveMesh(checkerMesh);
                var renderer = panel.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = checkerMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                float wingX = x + side * 2.5f;
                float wingGround = Ground(wingX);
                float wingHeight = underside + .75f - wingGround;
                Box(span, "Side enclosure", new Vector3(wingX, wingGround + wingHeight / 2, .95f),
                    new Vector3(3.25f, wingHeight, depth - 1f), stone);
            }

            float Ground(float across)
            {
                Vector3 point = span.TransformPoint(across, 0, 0);
                float y = grass.Max(surface => Cast(surface, point, out var hit) ? hit.point.y : float.NegativeInfinity);
                if (!float.IsFinite(y)) throw new InvalidOperationException($"Missing ground at {point}.");
                return y - origin.y;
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

        }

        static bool Cast(MeshCollider mesh, Vector3 point, out RaycastHit hit) =>
            mesh.Raycast(new Ray(point + Vector3.up * 20, Vector3.down), out hit, 40f);

        static Material Paint(string name, Color colour)
        {
            string path = Folder + "/" + name + ".mat";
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

        static Mesh SaveMesh(Mesh mesh)
        {
            string path = Folder + "/" + mesh.name + ".asset";
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved)
            {
                EditorUtility.CopySerialized(mesh, saved);
                Object.DestroyImmediate(mesh);
                return saved;
            }

            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }
    }
}
