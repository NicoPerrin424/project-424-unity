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
    static class GoodwoodBaleBoards
    {
        internal const string Name = "Hay bale signs";
        const string Folder = "Assets/Locations/Goodwood/";

        internal static GameObject Add(Transform track, RecordedLap lap)
        {
            var root = new GameObject(Name);
            root.transform.SetParent(track, false);
            var hay = track.Find("GunnarHay").GetComponent<MeshCollider>();
            var grass = track.GetComponentsInChildren<MeshCollider>()
                .Where(collider => collider.sharedMaterial && collider.sharedMaterial.name == "Grass").ToArray();
            var road = track.Find("GunnarRoad").GetComponent<MeshCollider>();
            var distance = GoodwoodWoodland.LapDistances(lap);
            var white = Paint("Board face", "Standard", new Color(.92f, .92f, .87f));
            var black = Paint("Chevron ink", "Standard", new Color(.035f, .043f, .047f));
            var logo = Paint("Goodwood board lettering", "Unlit/Transparent", Color.white);
            logo.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "Main Bridge/Goodwood fascia artwork.png");
            EditorUtility.SetDirty(logo);
            Physics.SyncTransforms();

            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var faces = new[] { new List<int>(), new List<int>(), new List<int>() };
            int brands = 0, arrows = 0;
            foreach (var range in new[] { (20, 140), (185, 275), (328, 572), (617, 773), (945, 1075) })
                for (int station = range.Item1; station < range.Item2; station += 11)
                    for (int side = -1; side <= 1; side += 2)
                        if (Place(station + (side > 0 ? 3 : 0), side, 0)) brands++;

            // Outer bale faces for the right-hand turn one and house bend, then the uphill left.
            foreach (var corner in new[] { (185, -1, 1), (334, -1, 1), (880, 1, -1), (897, 1, -1), (919, 1, -1) })
                for (int offset = 0; offset < 3; offset++)
                    if (Place(corner.Item1 + offset * 5, corner.Item2, corner.Item3))
                    {
                        arrows++;
                        Debug.Log($"Chevron at {corner.Item1 + offset * 5} m, side {corner.Item2}.");
                    }
            if (brands == 0 || arrows == 0) throw new InvalidOperationException("Could not place Goodwood bale signs.");

            var mesh = new Mesh { name = "Hay Bale Signs" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = faces.Length;
            for (int i = 0; i < faces.Length; i++) mesh.SetTriangles(faces[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            string path = Folder + "Hay Bale Signs.asset";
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
            root.AddComponent<MeshFilter>().sharedMesh = saved;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { white, black, logo };
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            Debug.Log($"Goodwood bale signs: {brands} branding boards and {arrows} chevron boards.");
            return root;

            bool Place(float station, int side, int arrow)
            {
                int index = GoodwoodWoodland.SampleAt(distance, station);
                var centre = lap[index].position;
                var along = Vector3.ProjectOnPlane(lap[index + 9].position - lap[index - 9].position, Vector3.up).normalized;
                var outward = Vector3.Cross(Vector3.up, along) * side;
                if (!road.Raycast(new Ray(centre + Vector3.up * 16, Vector3.down), out var surface, 32)) return false;
                if (arrow == 0)
                {
                    if (!HasOriginalFace()) return false;
                    // At a seam, keep the panel on the same wall and move it to the nearest full face.
                    foreach (float shift in new[] { 0f, -.4f, .4f, -.8f, .8f, -1.2f, 1.2f, -1.6f, 1.6f, -2f, 2f })
                    {
                        var nearby = surface.point + along * shift;
                        if (PlaceOnFace(nearby)) return true;
                    }
                    throw new InvalidOperationException($"Cannot fit the branding panel at {station:F0} m, side {side}.");
                }
                return PlaceOnFace(surface.point);

                bool HasOriginalFace()
                {
                    for (float height = .58f; height >= .38f; height -= .10f)
                        if (hay.Raycast(new Ray(surface.point + Vector3.up * height, outward), out var hit, 22f) &&
                            Vector3.Dot(Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized, -outward) >= .55f) return true;
                    return false;
                }

                bool PlaceOnFace(Vector3 basePoint)
                {
                    for (float height = .58f; height >= .38f; height -= .10f)
                    {
                        var ray = new Ray(basePoint + Vector3.up * height, outward);
                        if (!hay.Raycast(ray, out var hit, 22f)) continue;
                        var front = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
                        if (Vector3.Dot(front, -outward) < .55f) continue;
                        var right = Vector3.Cross(front, Vector3.up);
                        float halfWidth = arrow == 0 ? .94f : 1.09f;
                        const float halfHeight = .24f;
                        var origin = hit.point + front * .09f;
                        if (arrow == 0)
                        {
                            if (!TryCentreBrand(hit, front, right, ref halfWidth, out origin, out float boardHalfHeight))
                                continue;
                        Quad(0, origin, right, front, halfWidth, boardHalfHeight);
                            Quad(2, origin + front * .008f, right, front, halfWidth * (.84f / .94f), boardHalfHeight * (.205f / .24f));
                        }
                        else
                        {
                            Quad(0, origin, right, front, halfWidth, halfHeight);
                            for (int i = -1; i <= 1; i++)
                            {
                                var tip = origin + right * (.61f * i) + front * .012f;
                                var top = tip + right * (-.22f * arrow) + Vector3.up * .19f;
                                var mid = tip + right * (.03f * arrow);
                                var bottom = tip + right * (-.22f * arrow) + Vector3.down * .19f;
                                var thickness = right * (-.15f * arrow);
                                Face(1, top, top + thickness, mid, mid + thickness, front);
                                Face(1, mid, mid + thickness, bottom, bottom + thickness, front);
                            }
                        }
                        return true;
                    }
                    return false;
                }
            }

            bool TryCentreBrand(RaycastHit seed, Vector3 front, Vector3 right, ref float halfWidth,
                out Vector3 origin, out float halfHeight)
            {
                origin = default;
                halfHeight = 0;
                // Measure the vertical face hit by the road-side ray. Sampling through the face
                // keeps a bale behind it, or an unrelated bale above it, out of the measurement.
                if (!FindSpan(seed.point, front, out float bottom, out float top)) return false;
                float centre = (bottom + top) * .5f;
                var midpoint = new Vector3(seed.point.x, centre, seed.point.z);
                if (!FaceAt(midpoint, front, out var middle)) return false;

                // Shorten panels at joins and tight curves until the entire face has straw behind it.
                for (; halfWidth >= .34f; halfWidth -= .10f)
                {
                    float margin = (top - bottom) * .5f;
                    float surfaceDepth = 0;
                    bool fits = true;
                    for (int sample = -2; sample <= 2; sample++)
                    {
                        var point = middle.point + right * (halfWidth * sample / 2);
                        if (!FindSpan(point, front, out float low, out float high) ||
                            !FaceAt(point, front, out var backing))
                        {
                            fits = false;
                            break;
                        }
                        margin = Mathf.Min(margin, Mathf.Min(centre - low, high - centre));
                        surfaceDepth = Mathf.Max(surfaceDepth, Vector3.Dot(backing.point - middle.point, front));
                    }
                    if (!fits || margin < .12f || surfaceDepth > .075f) continue;
                    halfHeight = Mathf.Min(.24f, margin - .045f);
                    origin = middle.point + front * (surfaceDepth + .014f);
                    return true;
                }
                return false;
            }

            bool FindSpan(Vector3 point, Vector3 front, out float bottom, out float top)
            {
                bottom = top = point.y;
                if (!FaceAt(point, front, out _)) return false;
                if (!FindEdge(-1, out bottom) || !FindEdge(1, out top)) return false;

                // The face's bevel can still answer a horizontal ray above the visible edge.
                // Measure the top just inside the face, and clip the bottom to the verge.
                var behind = point - front * .12f;
                if (hay.Raycast(new Ray(behind + Vector3.up * 2.6f, Vector3.down), out var crest, 3.2f) &&
                    crest.point.y >= point.y - .08f)
                    top = Mathf.Min(top, crest.point.y);
                var verge = new Ray(point + front * .12f + Vector3.up * 2.6f, Vector3.down);
                foreach (var surface in grass)
                    if (surface.Raycast(verge, out var ground, 5.2f)) bottom = Mathf.Max(bottom, ground.point.y);
                return top > bottom;

                bool FindEdge(int direction, out float edge)
                {
                    edge = point.y;
                    const float step = .06f;
                    for (int i = 1; i <= 42; i++)
                    {
                        float outside = i * step;
                        if (FaceAt(point + Vector3.up * (outside * direction), front, out _)) continue;
                        float inside = outside - step;
                        for (int refinement = 0; refinement < 7; refinement++)
                        {
                            float middle = (inside + outside) * .5f;
                            if (FaceAt(point + Vector3.up * (middle * direction), front, out _)) inside = middle;
                            else outside = middle;
                        }
                        edge = point.y + direction * inside;
                        return true;
                    }
                    return false;
                }
            }

            bool FaceAt(Vector3 point, Vector3 front, out RaycastHit hit)
            {
                const float reach = .22f;
                return hay.Raycast(new Ray(point + front * reach, -front), out hit, reach * 2) &&
                    Vector3.Dot(hit.normal, front) > .65f && Mathf.Abs(hit.normal.y) < .40f;
            }

            void Quad(int submesh, Vector3 point, Vector3 right, Vector3 front, float width, float height)
            {
                var x = right * width;
                var y = Vector3.up * height;
                Face(submesh, point - x - y, point + x - y, point - x + y, point + x + y, front);
            }

            void Face(int submesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 front)
            {
                int i = vertices.Count;
                vertices.AddRange(new[] { track.InverseTransformPoint(a), track.InverseTransformPoint(b),
                    track.InverseTransformPoint(c), track.InverseTransformPoint(d) });
                uv.AddRange(new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one });
                faces[submesh].AddRange(Vector3.Dot(Vector3.Cross(b - a, c - a), front) > 0
                    ? new[] { i, i + 1, i + 2, i + 2, i + 1, i + 3 }
                    : new[] { i, i + 2, i + 1, i + 2, i + 3, i + 1 });
            }
        }

        static Material Paint(string name, string shader, Color colour)
        {
            string path = Folder + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material) return material;
            material = new Material(Shader.Find(shader)) { name = name, color = colour };
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .08f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
    }
}
