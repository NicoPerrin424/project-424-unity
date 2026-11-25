using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Perrinn424.EditorTools
{
    /// <summary>Check the saved production vehicle and scene references after a model update.</summary>
    public static class Perrinn424CadProductionValidator
    {
        static readonly string[] Scenes = {
            "Assets/Scenes/424 Nordschleife Scene.unity",
            "Assets/Scenes/Testbeds/424 Nordschleife Scene Tech Demo.unity",
            "Assets/Scenes/424 Sandbox Scene.unity",
            "Assets/Hardware Integrations/Dynisma/Scenes/03 424 Dynisma Cave Nordschleife Standalone.unity"
        };

        [MenuItem("PERRINN 424/Development/Car/Validate production car", priority = 160)]
        public static void Run()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var setup = EditorSceneManager.GetSceneManagerSetup();
            var report = new List<string>();
            try
            {
                foreach (string path in new[] { "Assets/424 Setups/PERRINN 424 base.prefab", "Assets/424 Setups/PERRINN 424 Nordschleife.prefab" })
                {
                    var car = PrefabUtility.LoadPrefabContents(path);
                    try { Check(car); report.Add("PASS " + path); }
                    finally { PrefabUtility.UnloadPrefabContents(car); }
                }
                foreach (string path in Scenes)
                {
                    var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    var roots = scene.GetRootGameObjects();
                    if (roots.Any(g => g.name.Contains("V1 Mockup"))) throw new InvalidOperationException("Parked old car remains: " + path);
                    var cars = roots.Where(g => g.transform.Find("424 Onshape Body") != null).ToArray();
                    if (cars.Length != 1) throw new InvalidOperationException("Expected one production car: " + path);
                    Check(cars[0]); report.Add("PASS " + path);
                }
                Directory.CreateDirectory("Private/Onshape/Production");
                File.WriteAllLines("Private/Onshape/Production/production-validation.txt", report);
                Debug.Log("424_PRODUCTION_VALIDATION_PASS");
            }
            finally { if (!Application.isBatchMode) EditorSceneManager.RestoreSceneManagerSetup(setup); }
        }

        static void Check(GameObject car)
        {
            if (car.transform.Find("Onboard VR Dashboard") != null) Perrinn424HudSetup.Check(car);
            var body = car.transform.Find("424 Onshape Body");
            int layer = LayerMask.NameToLayer("Vehicles");
            if (body == null || car.layer != layer || body.GetComponentsInChildren<Transform>(true).Any(t => t.gameObject.layer != layer))
                throw new InvalidOperationException("Production graphics must use the Vehicles layer.");
            foreach (var renderer in car.GetComponentsInChildren<Renderer>(true))
            {
                string path = AnimationUtility.CalculateTransformPath(renderer.transform, car.transform);
                bool retained = path.StartsWith("Meshes/Perrinn 424 V2/Wheel ", StringComparison.Ordinal) || path == "Meshes/Perrinn 424 V2/Cockpit/424_Seat_Low";
                if (!retained && new[] { "Meshes/Perrinn 424 V2/", "Meshes/Perrinn 424 V3/", "Meshes/chassis narrow 2/", "Meshes/driver and equipment/" }.Any(p => path.StartsWith(p, StringComparison.Ordinal)))
                    throw new InvalidOperationException("Old car graphics remain: " + path);
            }
            CheckSteeringWheel(car);
            var projector = car.GetComponentInChildren<Projector>(true);
            if (projector != null && (projector.ignoreLayers & (1 << layer)) == 0) throw new InvalidOperationException("Ground shadow projects onto the vehicle.");
            var levels = body.GetComponent<LODGroup>().GetLODs();
            if (levels.Length != 2 || levels.Any(l => l.renderers.Any(r => r == null || r.GetComponent<MeshFilter>().sharedMesh == null || r.sharedMaterials.Any(m => m == null))))
                throw new InvalidOperationException("Production LOD geometry/material is missing.");
            var glass = AssetDatabase.LoadAssetAtPath<Material>("Assets/424 3D Model/Car Onshape 2026/Materials/CAD Glass.mat");
            var panes = body.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.name.StartsWith("Glass_LOD", StringComparison.Ordinal)).ToArray();
            if (glass == null || glass.shader.name != "PERRINN/CAD Race Glass" || ShaderUtil.ShaderHasError(glass.shader)
                || panes.Length != 2 || panes.Any(r => r.sharedMaterials.Length != 1 || r.sharedMaterial != glass))
                throw new InvalidOperationException("Both glass LODs must use the approved race-used glass shader and material.");
            const string wearPath = "Assets/424 3D Model/Car Onshape 2026/Materials/GlassRaceWear.png";
            var wearImporter = AssetImporter.GetAtPath(wearPath) as TextureImporter;
            if (AssetDatabase.GetAssetPath(glass.GetTexture("_WearTex")) != wearPath || wearImporter == null
                || wearImporter.sRGBTexture || !wearImporter.mipmapEnabled || wearImporter.wrapMode != TextureWrapMode.Clamp)
                throw new InvalidOperationException("Glass wear requires the approved linear, mipmapped, clamped mask.");
            var carbon = AssetDatabase.LoadAssetAtPath<Material>("Assets/424 3D Model/Car Onshape 2026/Materials/CAD Carbon.mat");
            var carbonSlots = body.GetComponentsInChildren<MeshRenderer>(true)
                .SelectMany(r => r.sharedMaterials)
                .Where(m => m != null && (m.name == "CAD Carbon" || m.name == "CAD Interior")).ToArray();
            if (carbon == null || carbonSlots.Length != 10 || carbonSlots.Any(m => m != carbon))
                throw new InvalidOperationException("Both body LODs must share one carbon material inside and outside.");
            foreach (var map in new[] { new[] { "_MainTex", "Albedo" }, new[] { "_BumpMap", "Normal" }, new[] { "_MetallicGlossMap", "Smoothness" } })
            {
                string expected = "Assets/424 3D Model/Car Onshape 2026/Materials/CarbonFineTwill_" + map[1] + ".png";
                if (AssetDatabase.GetAssetPath(carbon.GetTexture(map[0])) != expected || carbon.GetTextureScale(map[0]) != Vector2.one)
                    throw new InvalidOperationException("Approved fine-twill carbon map or scale differs: " + map[0]);
            }
            var eye = car.GetComponentsInChildren<Transform>(true).Single(t => t.name == "First Person View");
            if (Vector3.Distance(Perrinn424CadDriverPose.CarPosition(car.transform, eye), Perrinn424CadDriverPose.NewEye) > .00001f)
                throw new InvalidOperationException("Driver eye coordinates are incorrect.");
            var aero = car.GetComponentInChildren<Perrinn424Aerodynamics>(true);
            if (aero.drsFlap != body.Find("DRS Hinge") || aero.frontFlap != body.Find("Front Flap Hinge") || aero.drsFlap.childCount != 2 || aero.frontFlap.childCount != 2 || Mathf.Abs(aero.drsClosedAngle - 24.1f) > .0001f || Mathf.Abs(aero.drsOpenAngle) > .0001f)
                throw new InvalidOperationException("Production flap bindings are incorrect.");
            var hatch = body.GetComponent<Perrinn424CadHatch>();
            var parts = body.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Roof Hatch ", StringComparison.Ordinal)).ToArray();
            if (hatch == null || parts.Length != 4) throw new InvalidOperationException("Hatch parts are missing.");
            bool fitted = hatch.Fitted;
            hatch.SetFitted(false); if (parts.Any(t => t.gameObject.activeSelf)) throw new InvalidOperationException("Hatch removal failed.");
            hatch.SetFitted(true); if (parts.Any(t => !t.gameObject.activeSelf)) throw new InvalidOperationException("Hatch fitting failed.");
            hatch.SetFitted(fitted);
            body.GetComponent<Perrinn424CadBranding>().Initialize();
            var marks = car.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.name.StartsWith("Branding LOD", StringComparison.Ordinal)).ToArray();
            if (marks.Length != 2 || marks.Any(r => r.gameObject.layer != layer || r.sharedMaterial.mainTexture == null))
                throw new InvalidOperationException("Classic branding failed to initialize on the vehicle layer.");
        }
        // Preserve the painted white logo instead of silently falling back to
        // the legacy wheel material, which can leave only its normal-map outline.
        internal static void CheckSteeringWheel(GameObject car)
        {
            const string folder = "Assets/424 3D Model/Car Onshape 2026/Steering Wheel 2025/";
            var material = AssetDatabase.LoadAssetAtPath<Material>(folder + "424 Steering Wheel 2025.mat");
            var wheel = car.transform.Find("Meshes/424 Steering Wheel V2");
            var renderer = wheel ? wheel.GetComponent<MeshRenderer>() : null;
            if (!material || !renderer || renderer.sharedMaterials.Length != 1 || renderer.sharedMaterial != material
                || material.shader.name != "Standard" || material.color != Color.white || material.GetFloat("_Mode") != 0
                || !material.IsKeywordEnabled("_METALLICGLOSSMAP"))
                throw new InvalidOperationException("Steering wheel must retain the opaque white-logo material and metallic mask.");
            foreach (var map in new[] { new[] { "_MainTex", "BaseMap" }, new[] { "_MetallicGlossMap", "MaskMap" }, new[] { "_BumpMap", "Normal" } })
                if (AssetDatabase.GetAssetPath(material.GetTexture(map[0])) != folder + "424 Steering Wheel 2025 " + map[1] + ".png"
                    || material.GetTextureScale(map[0]) != Vector2.one || material.GetTextureOffset(map[0]) != Vector2.zero)
                    throw new InvalidOperationException("Steering-wheel logo map or UV mapping differs: " + map[0]);
        }
    }
}
