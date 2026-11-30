using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// These four source meshes are paint, not physical kerbs or raised barriers.
// Keep the FBX lossless and fit authored paint to the visible ground in world space.
// Compress the original clearance rather than imposing a new colour/layer order.
public static class SpaPaintSurfaces
{
    public const float Clearance = .003f;
    public const float HeightScale = .02f;
    public const string MeshFolder = SetupSpaScene.Root + "Paint Surfaces";
    public static readonly string[] Names = { "GROUND_GR_2", "GROUND_GR_3", "GROUND_GR_4", "GROUND_GR_5" };

    [MenuItem("PERRINN 424/Circuits/Spa/Fit painted stripes to ground")]
    public static void Repair()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode first.");
        var graphics = GameObject.Find("Spa Graphics");
        if (!graphics || graphics.scene.path != SetupSpaScene.ScenePath) throw new InvalidOperationException("Open the Spa driving scene first.");
        Apply(graphics, GameObject.Find("Spa Physics"));
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(graphics.scene);
        EditorSceneManager.SaveScene(graphics.scene);
    }

    public static void Apply(GameObject graphics, GameObject physics)
    {
        if (!graphics || !physics) throw new InvalidOperationException("Spa graphics and physics are required.");
        var surface = new Ground(graphics, physics);
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(SetupSpaScene.Root + "Geometry/Spa_Graphics.fbx");
        if (!source) throw new InvalidOperationException("Restore Spa source geometry first.");
        var originals = source.GetComponentsInChildren<MeshFilter>(true).Where(f => Names.Contains(f.name)).ToDictionary(f => f.name, f => f.sharedMesh);
        if (!AssetDatabase.IsValidFolder(MeshFolder)) AssetDatabase.CreateFolder(SetupSpaScene.Root.TrimEnd('/'), "Paint Surfaces");
        foreach (string name in Names)
        {
            var filter = graphics.GetComponentsInChildren<MeshFilter>(true).Single(f => f.name == name);
            var corrected = Fit(originals[name], null, filter.transform, surface);
            corrected.name = name + " - fitted paint";
            string path = MeshFolder + "/" + name.ToLowerInvariant().Replace('_', '-') + ".asset";
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved) { EditorUtility.CopySerialized(corrected, saved); UnityEngine.Object.DestroyImmediate(corrected); }
            else { AssetDatabase.CreateAsset(corrected, path); saved = corrected; }
            saved.UploadMeshData(false);
            filter.sharedMesh = saved;
            filter.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            // Update existing spatial output in place. Other chunks and their GUIDs stay intact.
            var chunks = filter.transform.Find(SpaGraphicsOptimization.ChunkRoot);
            if (chunks)
                foreach (var chunk in chunks.GetComponentsInChildren<MeshFilter>(true))
                {
                    // Start from the source triangles belonging to this existing cell.
                    // Repeating the repair never reprocesses previously fitted geometry.
                    var sourceMesh = originals[name];
                    var words = chunk.name.Split('_');
                    int cellX = int.Parse(words[words.Length - 2]), cellZ = int.Parse(words[words.Length - 1]);
                    var sourceVertices = sourceMesh.vertices; var indices = sourceMesh.triangles;
                    var selected = new List<int>();
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        var center = filter.transform.TransformPoint((sourceVertices[indices[i]] + sourceVertices[indices[i + 1]] + sourceVertices[indices[i + 2]]) / 3);
                        if (Mathf.FloorToInt(center.x / 400) != cellX || Mathf.FloorToInt(center.z / 400) != cellZ) continue;
                        selected.Add(indices[i]); selected.Add(indices[i + 1]); selected.Add(indices[i + 2]);
                    }
                    var part = Fit(sourceMesh, selected.ToArray(), chunk.transform, surface);
                    part.name = chunk.sharedMesh.name;
                    EditorUtility.CopySerialized(part, chunk.sharedMesh); chunk.sharedMesh.UploadMeshData(false); UnityEngine.Object.DestroyImmediate(part);
                    chunk.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                    EditorUtility.SetDirty(chunk.sharedMesh);
                }
        }
    }

    static Mesh Fit(Mesh original, int[] selectedIndices, Transform transform, Ground surface)
    {
        var source = original.vertices; var indices = selectedIndices ?? original.triangles;
        var normals = original.normals; var tangents = original.tangents; var colors = original.colors;
        var mesh = new Mesh { name = original.name };
        var uv = new List<Vector4>[8]; var dimensions = new int[8];
        for (int channel = 0; channel < 8; channel++)
        {
            var attribute = (VertexAttribute)((int)VertexAttribute.TexCoord0 + channel);
            if (!original.HasVertexAttribute(attribute)) continue;
            dimensions[channel] = original.GetVertexAttributeDimension(attribute); uv[channel] = new List<Vector4>(); original.GetUVs(channel, uv[channel]);
        }
        if (source.Length > 20000 || original.subMeshCount != 1) throw new InvalidOperationException("Unexpected Spa paint source layout.");
        var positions = new List<Vector3>(); var weights = new List<Vector3>(); var owners = new List<int>();
        Vector3 Position(int triangle, Vector3 weight)
        {
            var point = transform.TransformPoint(source[indices[triangle]] * weight.x + source[indices[triangle + 1]] * weight.y + source[indices[triangle + 2]] * weight.z);
            if (!surface.TryHeight(point, out float height)) throw new InvalidOperationException(mesh.name + ": no supporting ground at " + point);
            point.y = height + Clearance + (point.y - height) * HeightScale;
            return point;
        }
        Vector3 World(int triangle, Vector3 weight) => transform.TransformPoint(source[indices[triangle]] * weight.x + source[indices[triangle + 1]] * weight.y + source[indices[triangle + 2]] * weight.z);
        void Emit(int triangle, List<Vector3> polygon, Ground.Triangle ground)
        {
            for (int i = 1; i + 1 < polygon.Count; i++)
            {
                var wa = World(triangle, polygon[0]); var wb = World(triangle, polygon[i]); var wc = World(triangle, polygon[i + 1]);
                if (Mathf.Abs((wb.x - wa.x) * (wc.z - wa.z) - (wb.z - wa.z) * (wc.x - wa.x)) < .0000001f) continue;
                if (positions.Count + 3 > 300000) throw new InvalidOperationException("Spa paint subdivision vertex budget exceeded.");
                foreach (var weight in new[] { polygon[0], polygon[i], polygon[i + 1] })
                {
                    var point = World(triangle, weight);
                    if (ground != null) point.y = ground.Height(point) + Clearance + (point.y - ground.Height(point)) * HeightScale;
                    else point = Position(triangle, weight);
                    positions.Add(transform.InverseTransformPoint(point)); weights.Add(weight); owners.Add(triangle);
                }
            }
        }
        void Split(int triangle, List<Vector3> polygon, Vector3 first, Vector3 last, float orientation, out List<Vector3> inside, out List<Vector3> outside)
        {
            inside = new List<Vector3>(); outside = new List<Vector3>();
            double Distance(Vector3 weight) { var p = World(triangle, weight); return ((double)(last.x - first.x) * (p.z - first.z) - (double)(last.z - first.z) * (p.x - first.x)) * orientation; }
            var previous = polygon[polygon.Count - 1]; double before = Distance(previous);
            foreach (var current in polygon)
            {
                double after = Distance(current);
                if ((before >= 0) != (after >= 0))
                {
                    var cut = Vector3.LerpUnclamped(previous, current, (float)(before / (before - after)));
                    inside.Add(cut); outside.Add(cut);
                }
                if (after >= 0) inside.Add(current); else outside.Add(current);
                previous = current; before = after;
            }
        }
        for (int triangle = 0; triangle < indices.Length; triangle += 3)
        {
            var remaining = new List<List<Vector3>> { new List<Vector3> { Vector3.right, Vector3.up, Vector3.forward } };
            var a = World(triangle, Vector3.right); var b = World(triangle, Vector3.up); var c = World(triangle, Vector3.forward);
            foreach (var ground in surface.Supports(a, b, c))
            {
                var next = new List<List<Vector3>>();
                foreach (var polygon in remaining)
                {
                    var inside = polygon; float orientation = Mathf.Sign(ground.denominator);
                    var corners = new[] { ground.a, ground.b, ground.c };
                    for (int edge = 0; edge < 3 && inside.Count >= 3; edge++)
                    {
                        Split(triangle, inside, corners[edge], corners[(edge + 1) % 3], orientation, out var keep, out var outside);
                        if (outside.Count >= 3) next.Add(outside);
                        inside = keep;
                    }
                    if (inside.Count >= 3) Emit(triangle, inside, ground);
                }
                remaining = next;
                if (remaining.Count > 128) throw new InvalidOperationException("Spa paint clipping polygon budget exceeded.");
                if (remaining.Count == 0) break;
            }
            foreach (var polygon in remaining) Emit(triangle, polygon, null);
        }
        Vector4 Mix(int output, Func<int, Vector4> attribute)
        {
            int i = owners[output]; var w = weights[output];
            return attribute(indices[i]) * w.x + attribute(indices[i + 1]) * w.y + attribute(indices[i + 2]) * w.z;
        }
        mesh.indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(positions);
        if (normals.Length > 0) mesh.SetNormals(Enumerable.Range(0, positions.Count).Select(i => (Vector3)Mix(i, j => normals[j])).ToList());
        if (tangents.Length > 0) mesh.SetTangents(Enumerable.Range(0, positions.Count).Select(i => Mix(i, j => tangents[j])).ToList());
        if (colors.Length > 0) mesh.SetColors(Enumerable.Range(0, positions.Count).Select(i => (Color)Mix(i, j => colors[j])).ToList());
        for (int channel = 0; channel < 8; channel++) if (uv[channel] != null)
        {
            var values = Enumerable.Range(0, positions.Count).Select(i => Mix(i, j => uv[channel][j])).ToList();
            if (dimensions[channel] == 2) mesh.SetUVs(channel, values.Select(v => (Vector2)v).ToList());
            else if (dimensions[channel] == 3) mesh.SetUVs(channel, values.Select(v => (Vector3)v).ToList());
            else mesh.SetUVs(channel, values);
        }
        mesh.SetTriangles(Enumerable.Range(0, positions.Count).ToArray(), 0); mesh.RecalculateBounds();
        if (mesh.vertexCount == 0 || mesh.vertexCount != positions.Count) throw new InvalidOperationException("Spa paint output is empty.");
        Debug.Log("SPA_PAINT_FIT " + mesh.name + " vertices=" + positions.Count);
        return mesh;
    }

    // Small world-XZ grid; no runtime raycasts, colliders, scripts or processing.
    public sealed class Ground
    {
        const float Cell = 16;
        readonly Dictionary<Vector2Int, List<Triangle>> visual = new Dictionary<Vector2Int, List<Triangle>>();
        readonly Dictionary<Vector2Int, List<Triangle>> fallback = new Dictionary<Vector2Int, List<Triangle>>();
        public sealed class Triangle
        {
            public Vector3 a, b, c; public float denominator;
            public float Height(Vector3 p)
            {
                float u = ((p.x - a.x) * (c.z - a.z) - (p.z - a.z) * (c.x - a.x)) / denominator;
                float v = ((b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x)) / denominator;
                return a.y + u * (b.y - a.y) + v * (c.y - a.y);
            }
        }
        public IEnumerable<Triangle> Supports(Vector3 a, Vector3 b, Vector3 c)
        {
            var found = new HashSet<Triangle>();
            var lo = Key(Mathf.Min(a.x, b.x, c.x), Mathf.Min(a.z, b.z, c.z));
            var hi = Key(Mathf.Max(a.x, b.x, c.x), Mathf.Max(a.z, b.z, c.z));
            if ((hi.x - lo.x + 1L) * (hi.y - lo.y + 1L) > 4096) throw new InvalidOperationException("Unexpected Spa paint footprint.");
            var center = (a + b + c) / 3;
            for (int x = lo.x; x <= hi.x; x++) for (int z = lo.y; z <= hi.y; z++)
                if (visual.TryGetValue(new Vector2Int(x, z), out var values))
                    foreach (var triangle in values)
                        if (Mathf.Abs(triangle.Height(center) - center.y) < .6f) found.Add(triangle);
            if (found.Count > 4096) throw new InvalidOperationException("Spa paint support budget exceeded.");
            return found.OrderBy(t => Mathf.Abs(t.Height(center) - center.y));
        }
        public Ground(GameObject graphics, GameObject physics)
        {
            foreach (var filter in graphics.GetComponentsInChildren<MeshFilter>(true))
                if (!filter.transform.parent || filter.transform.parent.name != SpaGraphicsOptimization.ChunkRoot)
                    if (filter.name.StartsWith("ROAD_")) Add(filter, visual);
            foreach (var filter in physics.GetComponentsInChildren<MeshFilter>(true))
                if (!filter.name.StartsWith("1WALL")) Add(filter, fallback);
        }
        static Vector2Int Key(float x, float z) => new Vector2Int(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell));
        static void Add(MeshFilter filter, Dictionary<Vector2Int, List<Triangle>> grid)
        {
            var vertices = filter.sharedMesh.vertices; var indices = filter.sharedMesh.triangles;
            if (indices.Length > 1000000) throw new InvalidOperationException("Unexpected Spa ground triangle budget.");
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = filter.transform.TransformPoint(vertices[indices[i]]); var b = filter.transform.TransformPoint(vertices[indices[i + 1]]); var c = filter.transform.TransformPoint(vertices[indices[i + 2]]);
                float denominator = (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
                if (Mathf.Abs(denominator) < .000001f) continue;
                var lo = Key(Mathf.Min(a.x, b.x, c.x) - 1.25f, Mathf.Min(a.z, b.z, c.z) - 1.25f); var hi = Key(Mathf.Max(a.x, b.x, c.x) + 1.25f, Mathf.Max(a.z, b.z, c.z) + 1.25f);
                if ((hi.x - lo.x + 1L) * (hi.y - lo.y + 1L) > 4096) throw new InvalidOperationException("Unexpected Spa ground footprint: " + filter.name);
                var triangle = new Triangle { a = a, b = b, c = c, denominator = denominator };
                for (int x = lo.x; x <= hi.x; x++) for (int z = lo.y; z <= hi.y; z++)
                {
                    var key = new Vector2Int(x, z);
                    if (!grid.TryGetValue(key, out var list)) { list = new List<Triangle>(); grid.Add(key, list); }
                    list.Add(triangle);
                }
            }
        }
        // A few source endpoints overhang asphalt by at most 1.14 m. Continue the
        // nearest surface plane only there, within 1.25 m horizontally / .6 m vertically.
        public bool TryHeight(Vector3 point, out float height) => Sample(visual, point, 0, out height) || Sample(fallback, point, 0, out height) || Sample(visual, point, 1.25f, out height) || Sample(fallback, point, 1.25f, out height);
        static float EdgeDistance(Vector2 point, Vector3 first, Vector3 last)
        {
            var a = new Vector2(first.x, first.z); var delta = new Vector2(last.x - first.x, last.z - first.z);
            float along = delta.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude) : 0;
            return Vector2.Distance(point, a + along * delta);
        }
        static bool Sample(Dictionary<Vector2Int, List<Triangle>> grid, Vector3 p, float edge, out float height)
        {
            height = 0; float best = float.PositiveInfinity; bool found = false;
            if (!grid.TryGetValue(Key(p.x, p.z), out var candidates)) return false;
            foreach (var t in candidates)
            {
                float x = p.x - t.a.x, z = p.z - t.a.z;
                float u = (x * (t.c.z - t.a.z) - z * (t.c.x - t.a.x)) / t.denominator;
                float v = ((t.b.x - t.a.x) * z - (t.b.z - t.a.z) * x) / t.denominator;
                float scale = edge / Mathf.Abs(t.denominator);
                float U = new Vector2(t.c.x - t.a.x, t.c.z - t.a.z).magnitude * scale + .000001f;
                float V = new Vector2(t.b.x - t.a.x, t.b.z - t.a.z).magnitude * scale + .000001f;
                float W = new Vector2(t.c.x - t.b.x, t.c.z - t.b.z).magnitude * scale + .000001f;
                if (u < -U || v < -V || u + v > 1 + W) continue;
                float y = t.a.y + u * (t.b.y - t.a.y) + v * (t.c.y - t.a.y), distance = Mathf.Abs(y - p.y);
                if (distance >= .6f) continue;
                float horizontal = 0;
                if (u < 0 || v < 0 || u + v > 1)
                {
                    var point = new Vector2(p.x, p.z);
                    horizontal = Mathf.Min(EdgeDistance(point, t.a, t.b), EdgeDistance(point, t.b, t.c), EdgeDistance(point, t.c, t.a));
                    if (horizontal > edge + .0001f) continue;
                }
                float score = edge == 0 ? distance : horizontal + distance * .001f;
                if (score >= best) continue;
                best = score; height = y; found = true;
            }
            return found;
        }
    }
}
