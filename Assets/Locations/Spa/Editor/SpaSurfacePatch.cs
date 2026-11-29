using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// The source graphics omit the paved island beside the Les Combes approach.
// Its existing ROAD/ROADOFF collision meshes supply the original surface shape.
public static class SpaSurfacePatch
{
    public const string Name = "Hairpin paved island infill";
    const string MeshPath = SetupSpaScene.Root + "Hairpin Visual Infill.asset";

    public static void Apply(GameObject graphics, GameObject physics)
    {
        if (!graphics || !physics) throw new InvalidOperationException("Spa graphics and physics are required.");
        var pointsList = new List<Vector3>();
        var indicesList = new List<int>();
        foreach (var source in physics.GetComponentsInChildren<MeshFilter>().Where(f => f.name == "1ROADOFF" || f.name == "1ROAD_54"))
        {
            int offset = pointsList.Count;
            pointsList.AddRange(source.sharedMesh.vertices.Select(source.transform.TransformPoint));
            indicesList.AddRange(source.sharedMesh.triangles.Select(i => i + offset));
        }
        var points = pointsList.ToArray(); var indices = indicesList.ToArray();
        var selected = new List<int>();
        // Retain complete source triangles across this one island, including a
        // narrow overlap under its existing perimeter. No collider is added.
        for (int i = 0; i < indices.Length; i += 3)
        {
            var a = points[indices[i]]; var b = points[indices[i + 1]]; var c = points[indices[i + 2]];
            if (Mathf.Max(a.x, b.x, c.x) < -936 || Mathf.Min(a.x, b.x, c.x) > -860 ||
                Mathf.Max(a.z, b.z, c.z) < 1335 || Mathf.Min(a.z, b.z, c.z) > 1440) continue;
            selected.Add(indices[i]); selected.Add(indices[i + 1]); selected.Add(indices[i + 2]);
        }
        if (selected.Count == 0 || selected.Count > 15000) throw new InvalidOperationException("Unexpected Spa infill footprint.");
        var originals = selected.Distinct().ToArray();
        var remap = originals.Select((index, mapped) => (index, mapped)).ToDictionary(p => p.index, p => p.mapped);
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        bool created = !mesh;
        if (created) mesh = new Mesh { name = Name };
        else mesh.Clear();
        // Slightly below the existing visual perimeter to avoid coplanar flicker.
        mesh.vertices = originals.Select(i => graphics.transform.InverseTransformPoint(points[i] - Vector3.up * .025f)).ToArray();
        mesh.uv = originals.Select(i => new Vector2(points[i].x / 12, points[i].z / 24)).ToArray();
        var triangles = selected.Select(i => remap[i]).ToArray();
        if (graphics.transform.localToWorldMatrix.determinant < 0)
            for (int i = 0; i < triangles.Length; i += 3) { int swap = triangles[i]; triangles[i] = triangles[i + 1]; triangles[i + 1] = swap; }
        mesh.triangles = triangles; mesh.RecalculateNormals(); mesh.RecalculateBounds();
        if (created) AssetDatabase.CreateAsset(mesh, MeshPath);
        else EditorUtility.SetDirty(mesh);
        var existing = graphics.transform.Find(Name);
        var patch = existing ? existing.gameObject : new GameObject(Name);
        patch.transform.SetParent(graphics.transform, false);
        patch.transform.localPosition = Vector3.zero; patch.transform.localRotation = Quaternion.identity; patch.transform.localScale = Vector3.one;
        var filter = patch.GetComponent<MeshFilter>();
        if (!filter) filter = patch.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        var renderer = patch.GetComponent<MeshRenderer>();
        if (!renderer) renderer = patch.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(SetupSpaScene.Root + "Materials/ROAD_DARK1.mat");
        if (!renderer.sharedMaterial) throw new InvalidOperationException("Missing Spa asphalt material.");
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        GameObjectUtility.SetStaticEditorFlags(patch, StaticEditorFlags.BatchingStatic);
        Debug.Log("[Spa] Restored paved island visual surface: " + triangles.Length / 3 + " triangles; collision geometry unchanged.");
    }
}
