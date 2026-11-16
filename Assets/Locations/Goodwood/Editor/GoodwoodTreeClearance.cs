using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Perrinn424
{
    sealed class GoodwoodTreeClearance
    {
        // Small margins keep the clipped edges outside the five-metre envelope after float interpolation.
        const float Clearance = 5.1f;
        const float RoadEdgeMargin = .01f;
        const float CellSize = 12f;
        const float MinimumAreaSquared = 1e-10f;

        readonly Dictionary<Vector2Int, List<RoadPrism>> roadCells =
            new Dictionary<Vector2Int, List<RoadPrism>>();

        internal GoodwoodTreeClearance(MeshFilter road, MeshCollider asphalt, Transform woodland)
        {
            // Remove the large visible road sections first, then cover differences in the detailed collider.
            AddRoad(road.sharedMesh, woodland.worldToLocalMatrix * road.transform.localToWorldMatrix, 0);
            AddRoad(asphalt.sharedMesh, woodland.worldToLocalMatrix * asphalt.transform.localToWorldMatrix,
                (int)road.sharedMesh.GetIndexCount(0));
        }

        void AddRoad(Mesh mesh, Matrix4x4 toWoodland, int firstIndex)
        {
            var vertices = mesh.vertices;
            var indices = mesh.triangles;
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = toWoodland.MultiplyPoint3x4(vertices[i]);

            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = vertices[indices[i]];
                var b = vertices[indices[i + 1]];
                var c = vertices[indices[i + 2]];
                var normal = Vector3.Cross(b - a, c - a);
                if (normal.y <= .0001f) continue;
                var prism = new RoadPrism(a, b, c, normal, firstIndex + i);
                foreach (var cell in Cells(a, b, c, RoadEdgeMargin))
                {
                    if (!roadCells.TryGetValue(cell, out var prisms))
                    {
                        prisms = new List<RoadPrism>();
                        roadCells.Add(cell, prisms);
                    }
                    prisms.Add(prism);
                }
            }
        }

        internal void Trim(Mesh mesh)
        {
            var vertices = new List<Vector3>(mesh.vertices);
            var uv = new List<Vector2>(mesh.uv);
            var normals = new List<Vector3>(mesh.normals);
            var indices = mesh.triangles;
            var kept = new List<int>(indices.Length);
            var candidates = new SortedSet<RoadPrism>(Comparer<RoadPrism>.Create((a, b) => a.Index.CompareTo(b.Index)));
            var pieces = new List<List<Vertex>>();
            var next = new List<List<Vertex>>();

            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                var p = vertices[a];
                var q = vertices[b];
                var r = vertices[c];
                var bounds = new Bounds(p, Vector3.zero);
                bounds.Encapsulate(q);
                bounds.Encapsulate(r);
                candidates.Clear();
                foreach (var cell in Cells(p, q, r))
                    if (roadCells.TryGetValue(cell, out var prisms))
                        foreach (var prism in prisms)
                            if (prism.Overlaps(bounds)) candidates.Add(prism);

                if (candidates.Count == 0)
                {
                    KeepOriginal();
                    continue;
                }

                var original = new List<Vertex>(3) {
                    new Vertex(p, uv[a]), new Vertex(q, uv[b]), new Vertex(r, uv[c])
                };
                pieces.Clear();
                pieces.Add(original);
                foreach (var prism in candidates)
                {
                    next.Clear();
                    foreach (var piece in pieces)
                        prism.Subtract(piece, next);
                    var previous = pieces;
                    pieces = next;
                    next = previous;
                    if (pieces.Count == 0) break;
                }
                if (pieces.Count == 1 && ReferenceEquals(pieces[0], original))
                {
                    KeepOriginal();
                    continue;
                }

                foreach (var piece in pieces)
                {
                    int first = vertices.Count;
                    foreach (var vertex in piece)
                    {
                        vertices.Add(vertex.Position);
                        uv.Add(vertex.UV);
                        normals.Add(Vector3.up);
                    }
                    for (int j = 1; j < piece.Count - 1; j++)
                    {
                        if (!HasArea(piece[0].Position, piece[j].Position, piece[j + 1].Position)) continue;
                        kept.Add(first);
                        kept.Add(first + j);
                        kept.Add(first + j + 1);
                    }
                }

                void KeepOriginal()
                {
                    kept.Add(a);
                    kept.Add(b);
                    kept.Add(c);
                }
            }

            if (vertices.Count == mesh.vertexCount && kept.Count == indices.Length) return;

            mesh.indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(kept, 0);
        }

        static IEnumerable<Vector2Int> Cells(Vector3 a, Vector3 b, Vector3 c, float margin = 0)
        {
            int minX = Mathf.FloorToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - margin) / CellSize);
            int maxX = Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + margin) / CellSize);
            int minZ = Mathf.FloorToInt((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - margin) / CellSize);
            int maxZ = Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + margin) / CellSize);
            for (int x = minX; x <= maxX; x++)
                for (int z = minZ; z <= maxZ; z++)
                    yield return new Vector2Int(x, z);
        }

        static bool HasArea(Vector3 a, Vector3 b, Vector3 c) =>
            Vector3.Cross(b - a, c - a).sqrMagnitude > MinimumAreaSquared;

        readonly struct Vertex
        {
            internal readonly Vector3 Position;
            internal readonly Vector2 UV;

            internal Vertex(Vector3 position, Vector2 uv)
            {
                Position = position;
                UV = uv;
            }

            internal static Vertex Interpolate(Vertex a, Vertex b, float fraction) =>
                new Vertex(Vector3.LerpUnclamped(a.Position, b.Position, fraction),
                    Vector2.LerpUnclamped(a.UV, b.UV, fraction));
        }

        sealed class RoadPrism
        {
            // The three vertical sides follow the asphalt footprint. The sloped top
            // measures vertical clearance on grades and across the road camber.
            readonly (Vector3 inward, Vector3 point)[] planes;
            readonly Vector3 min;
            readonly Vector3 max;
            internal readonly int Index;

            internal RoadPrism(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, int index)
            {
                planes = new[] {
                    RoadSide(a, b),
                    RoadSide(b, c),
                    RoadSide(c, a),
                    (-normal.normalized, a + Vector3.up * Clearance)
                };
                var margin = new Vector3(RoadEdgeMargin, 0, RoadEdgeMargin);
                min = Vector3.Min(a, Vector3.Min(b, c)) - margin;
                max = Vector3.Max(a, Vector3.Max(b, c)) + margin + Vector3.up * Clearance;
                Index = index;
            }

            static (Vector3 inward, Vector3 point) RoadSide(Vector3 start, Vector3 end)
            {
                var inward = Vector3.Cross(Vector3.up, end - start).normalized;
                return (inward, start - inward * RoadEdgeMargin);
            }

            internal bool Overlaps(Bounds bounds) =>
                bounds.min.x <= max.x && bounds.max.x >= min.x &&
                bounds.min.z <= max.z && bounds.max.z >= min.z && bounds.min.y < max.y;

            internal void Subtract(List<Vertex> original, List<List<Vertex>> kept)
            {
                var bounds = new Bounds(original[0].Position, Vector3.zero);
                for (int i = 1; i < original.Count; i++) bounds.Encapsulate(original[i].Position);
                if (!Overlaps(bounds))
                {
                    kept.Add(original);
                    return;
                }

                var inside = original;
                var outside = new List<List<Vertex>>(4);
                foreach (var plane in planes)
                {
                    Split(inside, plane.inward, plane.point, out inside, out var remainder);
                    if (!HasArea(inside))
                    {
                        // This prism did not cover any of the polygon.
                        kept.Add(original);
                        return;
                    }
                    if (HasArea(remainder)) outside.Add(remainder);
                }
                kept.AddRange(outside);
            }

            static bool HasArea(List<Vertex> polygon)
            {
                for (int i = 1; i < polygon.Count - 1; i++)
                    if (GoodwoodTreeClearance.HasArea(polygon[0].Position, polygon[i].Position, polygon[i + 1].Position))
                        return true;
                return false;
            }

            static void Split(List<Vertex> polygon, Vector3 inward, Vector3 point,
                out List<Vertex> inside, out List<Vertex> outside)
            {
                inside = new List<Vertex>(polygon.Count + 1);
                outside = new List<Vertex>(polygon.Count + 1);
                var previous = polygon[polygon.Count - 1];
                float from = Vector3.Dot(inward, previous.Position - point);
                foreach (var current in polygon)
                {
                    float to = Vector3.Dot(inward, current.Position - point);
                    if ((from < 0) != (to < 0))
                    {
                        var crossing = Vertex.Interpolate(previous, current, from / (from - to));
                        inside.Add(crossing);
                        outside.Add(crossing);
                    }
                    (to < 0 ? outside : inside).Add(current);
                    previous = current;
                    from = to;
                }
            }
        }
    }
}
