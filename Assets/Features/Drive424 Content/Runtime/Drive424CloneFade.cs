using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Perrinn.Drive424
{
    // Per-car copies are allocated only on first overlap and reused until disposal.
    // Property blocks preserve the remote driver's paint and other per-slot overrides.
    public sealed class Drive424CloneFade : IDisposable
    {
        sealed class Slot
        {
            public MaterialPropertyBlock Original, Faded;
            public Color Colour;
            public bool Standard;
        }
        sealed class Mesh
        {
            public Renderer Renderer;
            public Material[] Original, Faded;
            public Slot[] Slots;
        }
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly Dictionary<Material, Material> materials = new Dictionary<Material, Material>();
        readonly Renderer[] renderers;
        readonly List<(Material Source, Material Copy)> lettering = new List<(Material, Material)>();
        float opacity = 1;
        public Drive424CloneFade(Renderer[] renderers) { this.renderers = renderers; }

        void Capture()
        {
            foreach (var renderer in renderers) {
                if (!renderer) continue;
                var mesh = new Mesh { Renderer = renderer, Original = renderer.sharedMaterials };
                mesh.Faded = new Material[mesh.Original.Length];
                mesh.Slots = new Slot[mesh.Original.Length];
                for (int i = 0; i < mesh.Original.Length; i++) {
                    var original = mesh.Original[i];
                    if (!original) continue;
                    bool standard = original.shader.name == "Standard" || original.shader.name == "Standard (Specular setup)";
                    var slot = new Slot { Standard = standard, Original = new MaterialPropertyBlock(), Faded = new MaterialPropertyBlock() };
                    renderer.GetPropertyBlock(slot.Original, i);
                    renderer.GetPropertyBlock(slot.Faded, i);
                    if (standard) slot.Colour = slot.Original.HasColor("_Color") ? slot.Original.GetColor("_Color") : original.color;
                    mesh.Slots[i] = slot;
                    if (!materials.TryGetValue(original, out var copy)) {
                        copy = new Material(original) { hideFlags = HideFlags.DontSave, name = original.name + " (overlap fade)" };
                        if (standard || copy.HasProperty("_SrcBlend")) {
                            if (standard) copy.SetFloat("_Mode", 2);
                            copy.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                            copy.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                            copy.SetInt("_ZWrite", 0);
                            copy.DisableKeyword("_ALPHATEST_ON");
                            copy.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                            copy.EnableKeyword("_ALPHABLEND_ON");
                        }
                        copy.SetOverrideTag("RenderType", "Transparent");
                        copy.renderQueue = (int)RenderQueue.Transparent;
                        materials.Add(original, copy);
                        if (original.shader.name == "PERRINN/Drive 424/Driver name") lettering.Add((original, copy));
                    }
                    mesh.Faded[i] = copy;
                }
                meshes.Add(mesh);
            }
        }
        public void SetOpacity(float value)
        {
            value = Mathf.Clamp01(value);
            // The shared dynamic font atlas may rebuild as other drivers join.
            if (value < 1) foreach (var font in lettering) font.Copy.mainTexture = font.Source.mainTexture;
            if (opacity == value) return;
            if (meshes.Count == 0 && value < 1) Capture();
            bool wasFaded = opacity < 1;
            opacity = value;
            foreach (var material in materials.Values)
                if (material.HasProperty("_Opacity")) material.SetFloat("_Opacity", value);
            foreach (var mesh in meshes) {
                if (!mesh.Renderer) continue;
                if (wasFaded != (value < 1)) mesh.Renderer.sharedMaterials = value < 1 ? mesh.Faded : mesh.Original;
                for (int i = 0; i < mesh.Slots.Length; i++) {
                    var slot = mesh.Slots[i];
                    if (slot == null || !slot.Standard) continue;
                    var colour = slot.Colour; colour.a *= value;
                    slot.Faded.SetColor("_Color", colour);
                    mesh.Renderer.SetPropertyBlock(value < 1 ? slot.Faded : slot.Original, i);
                }
            }
        }
        public void Dispose()
        {
            SetOpacity(1);
            foreach (var material in materials.Values)
                if (material) {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(material);
                    else UnityEngine.Object.DestroyImmediate(material);
                }
            materials.Clear(); meshes.Clear(); lettering.Clear();
        }
    }
}
