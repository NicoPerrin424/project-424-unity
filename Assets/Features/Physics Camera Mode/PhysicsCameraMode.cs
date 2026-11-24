using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VehiclePhysics;

namespace Perrinn424.CameraSystem
{
    public class PhysicsCameraMode : MonoBehaviour
    {
        public GameObject[] disableGameObjects = new GameObject[0];
        public VPKinematicWheelCollider[] wheelsToShowGizmos = new VPKinematicWheelCollider[0];

        readonly List<BodyRenderer> bodyRenderers = new List<BodyRenderer>();
        readonly Dictionary<Material, Material> transparentMaterials = new Dictionary<Material, Material>();
        readonly Dictionary<GameObject, bool> objectStates = new Dictionary<GameObject, bool>();
        readonly Dictionary<VPKinematicWheelCollider, bool> wheelStates = new Dictionary<VPKinematicWheelCollider, bool>();
        bool ownsVisuals;

        // Runtime camera ownership comes from CameraController, including viewed clones.
        public Camera RenderCamera { get; set; }

        sealed class BodyRenderer
        {
            public Renderer renderer;
            public Material[] original, transparent;
            public ShadowCastingMode shadows;
        }

        void OnEnable()
        {
            if (ownsVisuals) return;
            ownsVisuals = true;
            if (disableGameObjects != null)
                foreach (var item in disableGameObjects)
                    if (item && !objectStates.ContainsKey(item))
                    {
                        objectStates.Add(item, item.activeSelf);
                        item.SetActive(false);
                    }
            if (wheelsToShowGizmos != null)
                foreach (var wheel in wheelsToShowGizmos)
                    if (wheel && !wheelStates.ContainsKey(wheel))
                    {
                        wheelStates.Add(wheel, wheel.alwaysShowGizmos);
                        wheel.alwaysShowGizmos = true;
                    }
            ShowTransparentBody();
            Camera.onPreRender += BeforeCameraRender;
        }

        // Call immediately after copying the live hierarchy, while the clone is
        // inactive and before removing any components. Runtime inspection state
        // belongs to the viewed car, not to cars instantiated from it.
        public static void RestoreCloneVisuals(GameObject source, GameObject clone)
        {
            var modes = source.GetComponentsInChildren<PhysicsCameraMode>(true);
            bool needed = false;
            foreach (var mode in modes) needed |= mode.ownsVisuals;
            if (!needed) return;

            var originals = source.GetComponentsInChildren<Component>(true);
            var copies = clone.GetComponentsInChildren<Component>(true);
            if (originals.Length != copies.Length)
                throw new System.InvalidOperationException("Restore clone visuals before changing its hierarchy.");
            var counterparts = new Dictionary<Component, Component>();
            for (int i = 0; i < originals.Length; i++)
                if (originals[i]) counterparts.Add(originals[i], copies[i]);

            foreach (var mode in modes)
            {
                if (!mode.ownsVisuals) continue;
                foreach (var state in mode.objectStates)
                    if (state.Key)
                        counterparts[state.Key.transform].gameObject.SetActive(state.Value);
                foreach (var state in mode.wheelStates)
                    if (state.Key)
                        ((VPKinematicWheelCollider)counterparts[state.Key]).alwaysShowGizmos = state.Value;
                foreach (var state in mode.bodyRenderers)
                    if (state.renderer)
                    {
                        var renderer = (Renderer)counterparts[state.renderer];
                        renderer.sharedMaterials = state.original;
                        renderer.shadowCastingMode = state.shadows;
                    }
            }
        }

        void OnDisable()
        {
            if (!ownsVisuals) return;
            ownsVisuals = false;
            Camera.onPreRender -= BeforeCameraRender;
            RestoreBody();
            foreach (var state in objectStates)
                if (state.Key) state.Key.SetActive(state.Value);
            foreach (var state in wheelStates)
                if (state.Key) state.Key.alwaysShowGizmos = state.Value;
            objectStates.Clear();
            wheelStates.Clear();
        }

        void BeforeCameraRender(Camera camera)
        {
            if (!ownsVisuals || !RenderCamera) return;
            // VPP draws these in OnRenderObject for every camera. Keep the full
            // overlay on the driving output, out of mirrors and reflection cubemaps.
            foreach (var state in wheelStates)
                if (state.Key) state.Key.alwaysShowGizmos = camera == RenderCamera;
        }

        void ShowTransparentBody()
        {
            if (bodyRenderers.Count != 0) return;
            var car = GetComponentInParent<VehicleBase>(true);
            var body = car ? car.transform.Find("424 Onshape Body") : null;
            if (!body) return;
            // The CAD body is separate from the wheel, brake and suspension meshes.
            // Share one temporary copy per source material across LODs and moving flaps.
            foreach (var renderer in body.GetComponentsInChildren<Renderer>(true))
            {
                var state = new BodyRenderer {
                    renderer = renderer, original = renderer.sharedMaterials,
                    shadows = renderer.shadowCastingMode
                };
                state.transparent = new Material[state.original.Length];
                for (int i = 0; i < state.original.Length; i++)
                {
                    var original = state.original[i];
                    if (!original || original.shader.name != "Standard")
                    {
                        state.transparent[i] = original;
                        continue; // Preserve glass and other shaders without allocating copies.
                    }
                    if (transparentMaterials.TryGetValue(original, out var shared))
                    {
                        state.transparent[i] = shared;
                        continue;
                    }
                    var material = new Material(original);
                    transparentMaterials.Add(original, material);
                    state.transparent[i] = material;
                    material.SetFloat("_Mode", 2);
                    material.SetOverrideTag("RenderType", "Transparent");
                    material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    material.SetInt("_ZWrite", 0);
                    material.DisableKeyword("_ALPHATEST_ON");
                    material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    material.EnableKeyword("_ALPHABLEND_ON");
                    material.renderQueue = (int)RenderQueue.Transparent;
                    var colour = material.color;
                    colour.a *= 0.5f;
                    material.color = colour;
                }
                bodyRenderers.Add(state);
                renderer.sharedMaterials = state.transparent;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        void RestoreBody()
        {
            foreach (var state in bodyRenderers)
            {
                if (state.renderer)
                {
                    state.renderer.sharedMaterials = state.original;
                    state.renderer.shadowCastingMode = state.shadows;
                }
            }
            foreach (var material in transparentMaterials.Values)
                if (material)
                {
                    if (Application.isPlaying) Destroy(material);
                    else DestroyImmediate(material);
                }
            transparentMaterials.Clear();
            bodyRenderers.Clear();
        }
    }
}
