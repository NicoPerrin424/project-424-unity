using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
namespace Perrinn.Drive424
{
    // Runtime-only material copies. Authored materials and renderer paint blocks are untouched.
    public sealed class Drive424PairVisibility : IDisposable
    {
        sealed class Part {
            public Renderer renderer;
            public Material[] solid, ghost;
            public ShadowCastingMode shadows;
        }
        readonly List<Part> parts = new List<Part>();
        readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        bool? solidState;
        public Drive424PairVisibility(GameObject car)
        {
            var shader = Resources.Load<Shader>("Drive424PairGhost");
            if (shader == null) { Debug.LogWarning("Paired car transparency shader unavailable."); return; }
            foreach (var renderer in car.GetComponentsInChildren<Renderer>(true)) {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                var original = renderer.sharedMaterials; var ghost = (Material[])original.Clone(); bool changed = false;
                for (int i = 0; i < original.Length; i++) {
                    var material = original[i];
                    // Preserve glass, name labels and other authored transparent effects.
                    if (material == null || material.shader == null || !material.shader.name.StartsWith("Standard", StringComparison.Ordinal)
                        || material.renderQueue >= 3000) continue;
                    if (!copies.TryGetValue(material, out var copy)) {
                        copy = new Material(shader); copy.CopyPropertiesFromMaterial(material);
                        copy.name = material.name; // Paint selection uses the authored material name. copy.renderQueue = 3000;
                        copy.SetFloat("_CollisionOpacity", .55f); copies.Add(material, copy);
                    }
                    ghost[i] = copy; changed = true;
                }
                if (changed) parts.Add(new Part { renderer = renderer, solid = original, ghost = ghost, shadows = renderer.shadowCastingMode });
            }
        }
        public void SetSolid(bool solid)
        {
            if (solidState == solid) return;
            solidState = solid;
            foreach (var part in parts) if (part.renderer != null) {
                part.renderer.sharedMaterials = solid ? part.solid : part.ghost;
                part.renderer.shadowCastingMode = solid ? part.shadows : ShadowCastingMode.Off;
            }
        }
        public void Dispose()
        {
            SetSolid(true);
            foreach (var material in copies.Values) {
                if (Application.isPlaying) UnityEngine.Object.Destroy(material); else UnityEngine.Object.DestroyImmediate(material);
            }
            copies.Clear(); parts.Clear();
        }
    }
}
