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

        sealed class BodyRenderer
        {
            public Renderer renderer;
            public Material[] original, transparent;
            public ShadowCastingMode shadows;
        }

        void OnEnable()
        {
            SetGameObjectsActive(disableGameObjects, false);
            SetWheelGizmos(true);
            ShowTransparentBody();
        }

        void OnDisable()
        {
            RestoreBody();
            SetGameObjectsActive(disableGameObjects, true);
            SetWheelGizmos(false);
        }

        void ShowTransparentBody()
        {
            if (bodyRenderers.Count != 0) return;
            var car = GetComponentInParent<VehicleBase>(true);
            var body = car ? car.transform.Find("424 Onshape Body") : null;
            if (!body) return;
            // The CAD body is separate from the wheel, brake and suspension meshes.
            // Clone materials only for this view, including both LODs and moving flaps.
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
                    if (!original) continue;
                    var material = new Material(original);
                    state.transparent[i] = material;
                    if (material.shader.name != "Standard") continue; // Preserve the clear glass shader.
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
                foreach (var material in state.transparent)
                    if (material)
                    {
                        if (Application.isPlaying) Destroy(material);
                        else DestroyImmediate(material);
                    }
            }
            bodyRenderers.Clear();
        }

        static void SetGameObjectsActive(GameObject[] objects, bool active)
        {
            if (objects == null) return;
            foreach (var item in objects) if (item) item.SetActive(active);
        }

        void SetWheelGizmos(bool show)
        {
            if (wheelsToShowGizmos == null) return;
            foreach (var wheel in wheelsToShowGizmos)
                if (wheel) wheel.alwaysShowGizmos = show;
        }
    }
}
