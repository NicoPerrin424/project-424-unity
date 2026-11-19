using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Perrinn424.EditorTools
{
    // Only the audited runoff pairs are candidates. Keep their objects/colliders;
    // disable a renderer only after checking its complete rendered surface again.
    public static class LeMansDuplicateGeometry
    {
        static readonly string[,] RunoffPairs = {
            {"mesh_1012.003", "mesh_1012.006"}, {"mesh_106.001", "mesh_106.003"},
            {"mesh_1122", "mesh_1122.003"}, {"mesh_1123", "mesh_1123.002"},
            {"mesh_1125", "mesh_1125.002"}, {"mesh_132", "mesh_132.004"},
            {"mesh_142", "mesh_142.002"}, {"mesh_1660", "mesh_1660.002"},
            {"mesh_202.001", "mesh_202.003"}, {"mesh_263", "mesh_263.002"},
            {"mesh_264", "mesh_264.003"}, {"mesh_430", "mesh_430.002"}
        };
        const int MaximumTriangles = 100000;

        public static int DisableConfirmedRunoffDuplicates(GameObject environment)
        {
            if (!environment) return 0;
            var category = environment.transform.Find("Visual Track Surface");
            if (!category) return 0;
            int disabled = 0;
            for (int i = 0; i < RunoffPairs.GetLength(0); i++) {
                var first = category.Find(RunoffPairs[i, 0]);
                var second = category.Find(RunoffPairs[i, 1]);
                var keep = first ? first.GetComponent<MeshRenderer>() : null;
                var duplicate = second ? second.GetComponent<MeshRenderer>() : null;
                if (!keep || !duplicate || !keep.enabled || !duplicate.enabled
                    || !keep.gameObject.activeInHierarchy || !duplicate.gameObject.activeInHierarchy) continue;
                if (SameSurface(keep, duplicate)) { duplicate.enabled = false; disabled++; }
                else Debug.LogWarning("[LeMans] Runoff pair changed; both renderers retained: "
                    + RunoffPairs[i, 0] + " / " + RunoffPairs[i, 1]);
            }
            return disabled;
        }

        public static bool SameSurface(MeshRenderer first, MeshRenderer second)
        {
            if (!first || !second || first.forceRenderingOff || second.forceRenderingOff || first.HasPropertyBlock() || second.HasPropertyBlock()
                || first.additionalVertexStreams || second.additionalVertexStreams
                || first.GetComponentInParent<Rigidbody>() || second.GetComponentInParent<Rigidbody>()
                || first.GetComponentInParent<LODGroup>() || second.GetComponentInParent<LODGroup>()) return false;
            for (int i = 0; i < 16; i++) if (first.localToWorldMatrix[i] != second.localToWorldMatrix[i]) return false;
            if (first.gameObject.layer != second.gameObject.layer || first.shadowCastingMode != second.shadowCastingMode
                || first.receiveShadows != second.receiveShadows || first.receiveGI != second.receiveGI
                || first.lightProbeUsage != second.lightProbeUsage || first.reflectionProbeUsage != second.reflectionProbeUsage
                || first.probeAnchor != second.probeAnchor || first.lightProbeProxyVolumeOverride != second.lightProbeProxyVolumeOverride
                || first.lightmapIndex != second.lightmapIndex || first.realtimeLightmapIndex != second.realtimeLightmapIndex
                || first.lightmapScaleOffset != second.lightmapScaleOffset || first.realtimeLightmapScaleOffset != second.realtimeLightmapScaleOffset
                || first.sortingLayerID != second.sortingLayerID || first.sortingOrder != second.sortingOrder
                || first.renderingLayerMask != second.renderingLayerMask || first.motionVectorGenerationMode != second.motionVectorGenerationMode
                || GameObjectUtility.GetStaticEditorFlags(first.gameObject) != GameObjectUtility.GetStaticEditorFlags(second.gameObject)) return false;
            var materials = first.sharedMaterials; var other = second.sharedMaterials;
            if (materials.Length == 0 || materials.Length != other.Length) return false;
            for (int i = 0; i < materials.Length; i++) {
                var material = materials[i];
                if (!material || material != other[i] || material.name != "greenconc" || material.renderQueue >= 3000
                    || material.GetTag("RenderType", false, "") == "Transparent"
                    || material.IsKeywordEnabled("_ALPHABLEND_ON") || material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON")) return false;
            }
            var a = first.GetComponent<MeshFilter>(); var b = second.GetComponent<MeshFilter>();
            if (!a || !b || !a.sharedMesh || !b.sharedMesh || !a.sharedMesh.isReadable || !b.sharedMesh.isReadable
                || a.sharedMesh.subMeshCount != materials.Length || b.sharedMesh.subMeshCount != materials.Length
                || !first.bounds.center.Equals(second.bounds.center) || !first.bounds.size.Equals(second.bounds.size)) return false;
            var faces = Faces(a.sharedMesh); var otherFaces = Faces(b.sharedMesh);
            if (faces == null || otherFaces == null || faces.Count != otherFaces.Count) return false;
            faces.Sort(StringComparer.Ordinal); otherFaces.Sort(StringComparer.Ordinal);
            for (int i = 0; i < faces.Count; i++) if (faces[i] != otherFaces[i]) return false;
            return true;
        }

        static List<string> Faces(Mesh mesh)
        {
            long triangles = 0;
            for (int sub = 0; sub < mesh.subMeshCount; sub++) {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) return null;
                triangles += (long)mesh.GetIndexCount(sub) / 3;
            }
            if (triangles == 0 || triangles > MaximumTriangles || mesh.vertexCount > 300000) return null;
            var positions = mesh.vertices; var normals = mesh.normals; var tangents = mesh.tangents; var colors = mesh.colors;
            var uvs = new List<Vector4>[8]; var dimensions = new int[8];
            for (int ch = 0; ch < 8; ch++) {
                uvs[ch] = new List<Vector4>(); mesh.GetUVs(ch, uvs[ch]);
                if (uvs[ch].Count > 0) dimensions[ch] = mesh.GetVertexAttributeDimension((VertexAttribute)((int)VertexAttribute.TexCoord0 + ch));
            }
            var vertices = new string[positions.Length];
            for (int i = 0; i < vertices.Length; i++) {
                var text = new StringBuilder(); text.Append('p'); Append(text, positions[i]);
                if (normals.Length == vertices.Length) { text.Append('n'); Append(text, normals[i]); }
                if (tangents.Length == vertices.Length) { text.Append('t'); Append(text, tangents[i]); }
                if (colors.Length == vertices.Length) { text.Append('c'); var c = colors[i]; Append(text, new Vector4(c.r, c.g, c.b, c.a)); }
                for (int ch = 0; ch < 8; ch++) if (uvs[ch].Count == vertices.Length) {
                    text.Append('u').Append(ch).Append(':').Append(dimensions[ch]); var uv = uvs[ch][i];
                    for (int k = 0; k < dimensions[ch]; k++) Append(text, uv[k]);
                }
                vertices[i] = text.ToString();
            }
            var result = new List<string>((int)triangles);
            for (int sub = 0; sub < mesh.subMeshCount; sub++) {
                var indices = mesh.GetTriangles(sub);
                for (int i = 0; i < indices.Length; i += 3) {
                    var a = vertices[indices[i]]; var b = vertices[indices[i + 1]]; var c = vertices[indices[i + 2]];
                    var first = a + "|" + b + "|" + c;
                    var second = b + "|" + c + "|" + a;
                    var third = c + "|" + a + "|" + b;
                    if (StringComparer.Ordinal.Compare(second, first) < 0) first = second;
                    if (StringComparer.Ordinal.Compare(third, first) < 0) first = third;
                    result.Add(sub + ":" + first);
                }
            }
            return result;
        }
        static void Append(StringBuilder text, float value) { text.Append(',').Append((value == 0 ? 0 : value).ToString("R", CultureInfo.InvariantCulture)); }
        static void Append(StringBuilder text, Vector3 v) { Append(text, v.x); Append(text, v.y); Append(text, v.z); }
        static void Append(StringBuilder text, Vector4 v) { Append(text, v.x); Append(text, v.y); Append(text, v.z); Append(text, v.w); }
    }
}
