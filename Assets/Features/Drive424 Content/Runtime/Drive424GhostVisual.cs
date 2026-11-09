using System;
using System.Collections.Generic;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Copy graphics only. Never instantiate a car prefab: Awake/OnEnable on its
    // controllers, recorders and hardware integrations would have side effects.
    public sealed class Drive424GhostVisual : IDisposable
    {
        public GameObject Root { get; private set; }
        readonly Dictionary<Transform, Transform> transforms = new Dictionary<Transform, Transform>();
        readonly Dictionary<Renderer, Renderer> renderers = new Dictionary<Renderer, Renderer>();
        readonly Transform source;
        public Drive424GhostVisual(GameObject car)
        {
            source = car.transform;
            Root = new GameObject("Round-trip ghost (graphics only)"); Root.SetActive(false); Root.layer = source.gameObject.layer;
            Root.transform.localScale = source.lossyScale;
            transforms.Add(source, Root.transform);
            foreach (var original in car.GetComponentsInChildren<Renderer>(true)) {
                if (!(original is MeshRenderer) && !(original is SkinnedMeshRenderer)) continue;
                Transform target = CopyTransform(original.transform);
                Renderer copy;
                var skin = original as SkinnedMeshRenderer;
                if (skin != null) {
                    var next = target.gameObject.AddComponent<SkinnedMeshRenderer>();
                    next.sharedMesh = skin.sharedMesh; next.localBounds = skin.localBounds; next.quality = skin.quality;
                    next.updateWhenOffscreen = skin.updateWhenOffscreen;
                    var bones = skin.bones; var mapped = new Transform[bones.Length];
                    for (int i = 0; i < bones.Length; i++) mapped[i] = bones[i] == null ? null : CopyTransform(bones[i]);
                    next.bones = mapped; next.rootBone = skin.rootBone == null ? null : CopyTransform(skin.rootBone);
                    for (int i = 0; skin.sharedMesh != null && i < skin.sharedMesh.blendShapeCount; i++) next.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                    copy = next;
                } else {
                    var filter = original.GetComponent<MeshFilter>();
                    var lettering = original.GetComponent<TextMesh>();
                    if (lettering != null) {
                        var text = target.gameObject.AddComponent<TextMesh>();
                        text.text = lettering.text; text.font = lettering.font; text.fontSize = lettering.fontSize;
                        text.fontStyle = lettering.fontStyle; text.characterSize = lettering.characterSize;
                        text.anchor = lettering.anchor; text.alignment = lettering.alignment; text.color = lettering.color;
                        text.richText = lettering.richText; text.lineSpacing = lettering.lineSpacing; text.offsetZ = lettering.offsetZ;
                        copy = text.GetComponent<MeshRenderer>();
                    } else {
                        if (filter == null || filter.sharedMesh == null) continue;
                        target.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                        copy = target.gameObject.AddComponent<MeshRenderer>();
                    }
                }
                copy.sharedMaterials = original.sharedMaterials;
                copy.enabled = original.enabled; copy.shadowCastingMode = original.shadowCastingMode;
                copy.receiveShadows = original.receiveShadows; copy.lightProbeUsage = original.lightProbeUsage;
                copy.reflectionProbeUsage = original.reflectionProbeUsage; copy.sortingOrder = original.sortingOrder;
                var properties = new MaterialPropertyBlock(); original.GetPropertyBlock(properties); copy.SetPropertyBlock(properties);
                for (int i = 0; i < original.sharedMaterials.Length; i++) { original.GetPropertyBlock(properties, i); copy.SetPropertyBlock(properties, i); }
                renderers.Add(original, copy);
            }
            foreach (var original in car.GetComponentsInChildren<LODGroup>(true)) {
                var group = CopyTransform(original.transform).gameObject.AddComponent<LODGroup>();
                var lods = original.GetLODs();
                for (int i = 0; i < lods.Length; i++) {
                    var matching = new List<Renderer>();
                    foreach (var renderer in lods[i].renderers) if (renderer != null && renderers.TryGetValue(renderer, out Renderer copy)) matching.Add(copy);
                    lods[i].renderers = matching.ToArray();
                }
                group.SetLODs(lods); group.localReferencePoint = original.localReferencePoint; group.size = original.size;
                group.fadeMode = original.fadeMode; group.animateCrossFading = original.animateCrossFading;
            }
        }
        Transform CopyTransform(Transform original)
        {
            if (transforms.TryGetValue(original, out Transform existing)) return existing;
            // Bones may reference an external rig. Copy it under the visual root,
            // without importing the camera or any source behaviour.
            Transform parent = original.parent == null || !original.IsChildOf(source) ? Root.transform : CopyTransform(original.parent);
            var copy = new GameObject(original.name).transform; copy.SetParent(parent, false);
            copy.localPosition = original.localPosition; copy.localRotation = original.localRotation; copy.localScale = original.localScale;
            copy.gameObject.layer = original.gameObject.layer; copy.gameObject.SetActive(original.gameObject.activeSelf);
            transforms.Add(original, copy); return copy;
        }
        public void Pose(Vector3 position, Quaternion rotation)
        {
            Root.transform.SetPositionAndRotation(position, rotation);
            // Wheel/suspension articulation is cosmetic in this body-only test;
            // use the local car's current articulation, not a second physics rig.
            foreach (var pair in transforms) if (pair.Key != null && pair.Key != source) {
                pair.Value.localPosition = pair.Key.localPosition; pair.Value.localRotation = pair.Key.localRotation;
                pair.Value.localScale = pair.Key.localScale; pair.Value.gameObject.SetActive(pair.Key.gameObject.activeSelf);
            }
            Root.SetActive(true);
        }
        public void Hide() { if (Root != null) Root.SetActive(false); }
        public void Dispose() { if (Root != null) UnityEngine.Object.Destroy(Root); Root = null; }
    }
}
