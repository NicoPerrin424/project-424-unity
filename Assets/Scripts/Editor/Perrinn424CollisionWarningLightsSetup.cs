using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Perrinn424.EditorTools
{
    /// <summary>Authors the shared car's rear warning lamps without circuit overrides.</summary>
    public static class Perrinn424CollisionWarningLightsSetup
    {
        const string BasePath = "Assets/424 Setups/PERRINN 424 base.prefab";
        const string MaterialPath = "Assets/424 3D Model/Car Onshape 2026/Materials/Collision Warning Red.mat";

        [MenuItem("PERRINN 424/Development/Car/Collisions/Configure rear warning lights", priority = 185)]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before authoring rear warning lights.");
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("PERRINN/Rear LED Glow"));
                material.color = new Color(3, 0, 0, 1);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            var car = PrefabUtility.LoadPrefabContents(BasePath);
            try
            {
                var warning = car.GetComponent<Perrinn424CollisionWarningLights>();
                if (warning == null) warning = car.AddComponent<Perrinn424CollisionWarningLights>();
                var previous = car.transform.Find("Collision warning lights");
                if (previous != null) UnityEngine.Object.DestroyImmediate(previous.gameObject);
                var group = new GameObject("Collision warning lights");
                group.layer = car.layer;
                group.transform.SetParent(car.transform, false);
                var carbon = AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/424 3D Model/Car Onshape 2026/Materials/CAD Carbon.mat");
                warning.lamps = new Renderer[2];
                for (int i = 0; i < 2; i++)
                {
                    // CAD endplate rear edges: x = +/-0.95, y = 0.7327..0.9527, z = -3.9699 m.
                    // Recess the strip into a small carbon housing just behind that edge.
                    float x = i == 0 ? -.946f : .946f;
                    AddBox(group.transform, i == 0 ? "Left housing" : "Right housing",
                        new Vector3(x, .8427f, -3.976f), new Vector3(.022f, .204f, .012f), carbon);
                    var lamp = AddBox(group.transform, i == 0 ? "Left rear LEDs" : "Right rear LEDs",
                        new Vector3(x, .8427f, -3.984f), new Vector3(.014f, .18f, .006f), material);
                    lamp.enabled = false;
                    warning.lamps[i] = lamp;
                }
                PrefabUtility.SaveAsPrefabAsset(car, BasePath);
            }
            finally { PrefabUtility.UnloadPrefabContents(car); }
            AssetDatabase.SaveAssets();
            Debug.Log("424_COLLISION_WARNING_LIGHTS_SETUP_PASS");
        }

        static Renderer AddBox(Transform parent, string name, Vector3 position, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.layer = parent.gameObject.layer;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = size;
            UnityEngine.Object.DestroyImmediate(box.GetComponent<Collider>());
            var renderer = box.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return renderer;
        }
    }
}
