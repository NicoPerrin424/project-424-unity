using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Perrinn424.EditorTools
{
    // Authoring policy: batching, planar-road shadows and guarded duplicate renderers.
    public static class LeMansGraphicsOptimisation
    {
        static readonly HashSet<string> FlatMaterials = new HashSet<string>(StringComparer.Ordinal) {
            "asph_mid", "asph_new", "asph_strip", "asphalt_b", "pits", "greenconc",
            "out", "out2", "lines", "skidmarks", "groove", "road_reflect", "porsche_stripes"
        };

        public static bool CanRemoveShadow(MeshRenderer renderer, Transform environment)
        {
            if (!renderer || !renderer.enabled || !renderer.transform.IsChildOf(environment)) return false;
            var category = renderer.transform;
            while (category.parent && category.parent != environment) category = category.parent;
            if (category.name != "Visual Track Surface") return false;
            var materials = renderer.sharedMaterials;
            if (materials.Length == 0) return false;
            foreach (var material in materials)
                if (!material || !FlatMaterials.Contains(material.name)) return false;
            var filter = renderer.GetComponent<MeshFilter>();
            if (!filter || !filter.sharedMesh || !filter.sharedMesh.isReadable) return false;
            // Reject banks, raised edges and sloping meshes, even if they use asphalt.
            var normals = filter.sharedMesh.normals;
            if (normals.Length != filter.sharedMesh.vertexCount || normals.Length == 0) return false;
            var matrix = renderer.transform.localToWorldMatrix.inverse.transpose;
            var worldNormal = matrix.MultiplyVector(normals[0]).normalized;
            // Gentle slopes are safe only when every face stays upward and planar.
            if (Vector3.Dot(worldNormal, Vector3.up) < .985f) return false;
            foreach (var normal in normals)
                if (Vector3.Dot(matrix.MultiplyVector(normal).normalized, worldNormal) < .999f) return false;
            float minimum = float.PositiveInfinity, maximum = float.NegativeInfinity;
            foreach (var vertex in filter.sharedMesh.vertices) {
                float height = Vector3.Dot(renderer.transform.TransformPoint(vertex), worldNormal);
                minimum = Mathf.Min(minimum, height); maximum = Mathf.Max(maximum, height);
            }
            return maximum - minimum <= .05f;
        }

        public static bool CanBatch(MeshRenderer renderer, Transform environment)
        {
            if (!renderer || !renderer.enabled || !renderer.transform.IsChildOf(environment)) return false;
            // Explicit authoring flags distinguish fixed scenery from movable markers.
            if ((GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) & StaticEditorFlags.OccludeeStatic) == 0)
                return false;
            if (renderer.GetComponentInParent<Rigidbody>()) return false;
            var filter = renderer.GetComponent<MeshFilter>();
            if (!filter || !filter.sharedMesh) return false;
            foreach (var material in renderer.sharedMaterials)
                if (!material || material.renderQueue >= 3000
                    || material.GetTag("DisableBatching", false, "False") != "False") return false;
            return renderer.sharedMaterials.Length > 0;
        }

        public static void Apply(GameObject environment)
        {
            foreach (var renderer in environment.GetComponentsInChildren<MeshRenderer>(true)) {
                if (CanRemoveShadow(renderer, environment.transform)) renderer.shadowCastingMode = ShadowCastingMode.Off;
                if (CanBatch(renderer, environment.transform))
                    GameObjectUtility.SetStaticEditorFlags(renderer.gameObject,
                        GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) | StaticEditorFlags.BatchingStatic);
            }
            LeMansDuplicateGeometry.DisableConfirmedRunoffDuplicates(environment);
        }
    }
}
