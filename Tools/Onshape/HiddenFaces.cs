// Copy into an isolated Unity project's Assets/Editor, along with the production
// body assets and prefab. See README.md. No runtime components are required.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class HiddenFaces
{
    [Serializable] public class Entry
    {
        public string name, path, guid;
        public long localId;
        public int vertices, triangles;
        public float[] matrix;
    }
    [Serializable] public class Manifest { public List<Entry> entries = new List<Entry>(); }
    [Serializable] public class Change
    {
        public string name, path, guid, sourceSha256;
        public long localId;
        public int before, removed, after;
    }
    [Serializable] public class Level { public int level, before, removed, after; public Change[] meshes; }
    [Serializable] public class Report { public Level[] lods; }
    [Serializable] public class Replacement
    {
        public string name, sourceGuid, targetGuid, targetPath;
        public long sourceId, targetId;
    }
    [Serializable] public class Replacements { public List<Replacement> meshes = new List<Replacement>(); }

    static string Argument(string key)
    {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, key);
        if (index < 0 || index + 1 == args.Length) throw new ArgumentException("Missing " + key);
        return args[index + 1];
    }
    static string Work { get { return Argument("-hiddenWork"); } }
    static GameObject Car { get { return AssetDatabase.LoadAssetAtPath<GameObject>(Argument("-hiddenPrefab")); } }
    static string Hash(byte[] bytes)
    {
        using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }
    static byte[] Geometry(MeshFilter filter, Transform body)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            var transform = body.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (var point in filter.sharedMesh.vertices)
            {
                var v = transform.MultiplyPoint3x4(point);
                writer.Write(v.x); writer.Write(v.y); writer.Write(v.z);
            }
            foreach (int index in filter.sharedMesh.triangles) writer.Write(index);
            return stream.ToArray();
        }
    }

    public static void Export()
    {
        ExportTo(Work);
        Debug.Log("424_HIDDEN_EXPORT_PASS");
    }
    static void ExportTo(string output)
    {
        Directory.CreateDirectory(output);
        var manifest = new Manifest();
        var body = Car.transform.Find("424 Onshape Body");
        foreach (var filter in body.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null) throw new InvalidOperationException(filter.name);
            string guid; long id;
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh, out guid, out id);
            var matrix = body.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var entry = new Entry { name = filter.name, path = AssetDatabase.GetAssetPath(mesh), guid = guid,
                localId = id, vertices = mesh.vertexCount, triangles = mesh.triangles.Length / 3, matrix = new float[16] };
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) entry.matrix[4 * r + c] = matrix[r, c];
            File.WriteAllBytes(Path.Combine(output, filter.name + ".bin"), Geometry(filter, body));
            manifest.entries.Add(entry);
        }
        File.WriteAllText(Path.Combine(output, "meshes.json"), JsonUtility.ToJson(manifest, true));
    }

    static Mesh Subset(Mesh original, HashSet<int> removed)
    {
        if (original.subMeshCount != 1 || original.blendShapeCount != 0 || original.bindposes.Length != 0)
            throw new InvalidOperationException("Expected an unskinned, single-submesh body part.");
        int[] indices = original.triangles;
        var retained = Enumerable.Range(0, indices.Length / 3).Where(t => !removed.Contains(t))
            .SelectMany(t => new[] { indices[3 * t], indices[3 * t + 1], indices[3 * t + 2] }).ToArray();
        int[] used = retained.Distinct().OrderBy(i => i).ToArray();
        var map = Enumerable.Repeat(-1, original.vertexCount).ToArray();
        for (int i = 0; i < used.Length; i++) map[used[i]] = i;
        var result = new Mesh { name = original.name, indexFormat = original.indexFormat };
        var sourcePoints = original.vertices;
        result.vertices = used.Select(i => sourcePoints[i]).ToArray();
        var normals = original.normals;
        var tangents = original.tangents;
        var colors = original.colors;
        if (normals.Length != 0) result.normals = used.Select(i => normals[i]).ToArray();
        if (tangents.Length != 0) result.tangents = used.Select(i => tangents[i]).ToArray();
        if (colors.Length != 0) result.colors = used.Select(i => colors[i]).ToArray();
        for (int channel = 0; channel < 8; channel++)
        {
            var attribute = (VertexAttribute)((int)VertexAttribute.TexCoord0 + channel);
            if (!original.HasVertexAttribute(attribute)) continue;
            int dimension = original.GetVertexAttributeDimension(attribute);
            var uv = new List<Vector4>(); original.GetUVs(channel, uv);
            var selected = used.Select(i => uv[i]).ToArray();
            if (dimension == 2) result.SetUVs(channel, selected.Select(v => new Vector2(v.x, v.y)).ToList());
            else if (dimension == 3) result.SetUVs(channel, selected.Select(v => new Vector3(v.x, v.y, v.z)).ToList());
            else if (dimension == 4) result.SetUVs(channel, selected.ToList());
            else throw new InvalidOperationException("Unexpected UV dimension.");
            var actualUv = new List<Vector4>(); result.GetUVs(channel, actualUv);
            if (!actualUv.SequenceEqual(selected)) throw new InvalidOperationException("A retained UV changed.");
        }
        result.triangles = retained.Select(i => map[i]).ToArray();
        result.bounds = original.bounds; // Keep LOD bounds/threshold behavior identical.
        // Assert every retained corner kept its precise position and attributes.
        var points = original.vertices; var actual = result.vertices;
        var outputNormals = result.normals; var outputTangents = result.tangents;
        for (int i = 0; i < used.Length; i++)
        {
            if (actual[i] != points[used[i]] || (normals.Length != 0 && outputNormals[i] != normals[used[i]])
                || (tangents.Length != 0 && outputTangents[i] != tangents[used[i]]))
                throw new InvalidOperationException("A retained vertex attribute changed.");
        }
        return result;
    }

    public static void Apply()
    {
        var report = JsonUtility.FromJson<Report>(File.ReadAllText(Path.Combine(Work, "hidden-faces-report.json")));
        var body = Car.transform.Find("424 Onshape Body");
        var replacements = new Replacements();
        foreach (var change in report.lods.SelectMany(l => l.meshes).Where(m => m.removed > 0))
        {
            var filter = body.GetComponentsInChildren<MeshFilter>(true).Single(f => f.name == change.name);
            if (Hash(Geometry(filter, body)) != change.sourceSha256) throw new InvalidOperationException("Stale geometry: " + change.name);
            string guid; long id;
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(filter.sharedMesh, out guid, out id);
            if (guid != change.guid || id != change.localId) throw new InvalidOperationException("Source mesh identity changed.");
            var bytes = File.ReadAllBytes(Path.Combine(Work, change.name + ".remove"));
            var removed = new HashSet<int>();
            for (int i = 0; i < bytes.Length; i += 4) removed.Add(BitConverter.ToInt32(bytes, i));
            if (removed.Count != change.removed || removed.Any(t => t < 0 || t >= change.before)) throw new InvalidOperationException("Invalid removal indices.");
            var output = Subset(filter.sharedMesh, removed);
            if (output.triangles.Length / 3 != change.after) throw new InvalidOperationException("Triangle count mismatch.");
            string sourcePath = AssetDatabase.GetAssetPath(filter.sharedMesh);
            string targetPath = sourcePath;
            if (sourcePath.EndsWith(".asset", StringComparison.Ordinal))
            {
                EditorUtility.CopySerialized(output, filter.sharedMesh);
                EditorUtility.SetDirty(filter.sharedMesh);
                UnityEngine.Object.DestroyImmediate(output);
            }
            else
            {
                targetPath = Path.GetDirectoryName(sourcePath) + "/Body Panels/" + change.name.Replace("_", " ") + " optimized.asset";
                var existing = AssetDatabase.LoadAssetAtPath<Mesh>(targetPath);
                if (existing == null) AssetDatabase.CreateAsset(output, targetPath);
                else
                {
                    EditorUtility.CopySerialized(output, existing);
                    EditorUtility.SetDirty(existing);
                    UnityEngine.Object.DestroyImmediate(output);
                }
            }
            var target = AssetDatabase.LoadAssetAtPath<Mesh>(targetPath);
            string targetGuid; long targetId;
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(target, out targetGuid, out targetId);
            replacements.meshes.Add(new Replacement { name = change.name, sourceGuid = guid, sourceId = id,
                targetGuid = targetGuid, targetId = targetId, targetPath = targetPath });
        }
        AssetDatabase.SaveAssets();
        File.WriteAllText(Path.Combine(Work, "mesh-replacements.json"), JsonUtility.ToJson(replacements, true));
        // Only replace exact MeshFilter references. Do not resave a prefab with
        // missing scripts in this isolated analysis project.
        string prefabPath = Argument("-hiddenPrefab");
        string yaml = File.ReadAllText(prefabPath);
        foreach (var replacement in replacements.meshes.Where(r => r.sourceGuid != r.targetGuid))
        {
            string before = "m_Mesh: {fileID: " + replacement.sourceId + ", guid: " + replacement.sourceGuid + ", type: 3}";
            string after = "m_Mesh: {fileID: " + replacement.targetId + ", guid: " + replacement.targetGuid + ", type: 2}";
            if (!yaml.Contains(before)) throw new InvalidOperationException("Cannot find prefab mesh reference.");
            yaml = yaml.Replace(before, after);
        }
        File.WriteAllText(prefabPath, yaml);
        AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);
        ExportTo(Path.Combine(Work, "after"));
        Debug.Log("424_HIDDEN_APPLY_PASS");
    }
}
