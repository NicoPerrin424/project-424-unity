using System;
using NUnit.Framework;
using Perrinn424.EditorTools;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public class Perrinn424SteeringAppearanceTests
{
    const string Folder = "Assets/424 3D Model/Car Onshape 2026/Steering Wheel 2025/";

    [TestCase("Assets/424 Setups/PERRINN 424 base.prefab")]
    [TestCase("Assets/424 Setups/PERRINN 424 Nordschleife.prefab")]
    public void SharedCarsRetainThePaintedLogoMaterial(string path)
    {
        var car = PrefabUtility.LoadPrefabContents(path);
        try { Perrinn424CadProductionValidator.CheckSteeringWheel(car); }
        finally { PrefabUtility.UnloadPrefabContents(car); }
    }

    [Test]
    public void ProductionValidationRejectsTheLegacyWheelMaterial()
    {
        var car = PrefabUtility.LoadPrefabContents("Assets/424 Setups/PERRINN 424 base.prefab");
        try
        {
            var wheel = car.transform.Find("Meshes/424 Steering Wheel V2").GetComponent<MeshRenderer>();
            wheel.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/424 3D Model/Steering Wheel V2/Materials/424_SteeringWheel_SE.mat");
            Assert.Throws<InvalidOperationException>(() => Perrinn424CadProductionValidator.CheckSteeringWheel(car));
        }
        finally { PrefabUtility.UnloadPrefabContents(car); }
    }

    [Test]
    public void ImportedLogoStaysWhiteAndNonMetallicAfterReimport()
    {
        var paths = new[] { Folder + "424 Steering Wheel 2025 BaseMap.png", Folder + "424 Steering Wheel 2025 MaskMap.png" };
        var readable = new bool[paths.Length];
        for (int i = 0; i < paths.Length; i++) readable[i] = ((TextureImporter)AssetImporter.GetAtPath(paths[i])).isReadable;
        try
        {
            for (int i = 0; i < paths.Length; i++)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(paths[i]);
                importer.isReadable = true;
                importer.SaveAndReimport();
            }
            CheckImportedLogo();
            foreach (string path in paths)
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            CheckImportedLogo();
        }
        finally
        {
            for (int i = 0; i < paths.Length; i++)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(paths[i]);
                importer.isReadable = readable[i];
                importer.SaveAndReimport();
            }
        }
    }

    static void CheckImportedLogo()
    {
        // Inspect Unity's imported texels directly; camera-render global state
        // must not turn a texture regression check into an empty GPU readback.
        var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "424 Steering Wheel 2025 BaseMap.png");
        var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "424 Steering Wheel 2025 MaskMap.png");
        int painted = 0, nonMetallic = 0;
        for (int y = 56; y < 87; y++)
            for (int x = 292; x < 338; x++)
            {
                float u = (x + .5f) / 512, v = (y + .5f) / 512;
                var colour = albedo.GetPixelBilinear(u, v);
                if (colour.r < .8f || colour.g < .8f || colour.b < .8f) continue;
                painted++;
                if (mask.GetPixelBilinear(u, v).r < .15f) nonMetallic++;
            }
        Assert.That(painted, Is.GreaterThan(30), "The imported colour texture must retain the filled white mark.");
        Assert.That(nonMetallic / (float)painted, Is.GreaterThan(.9f),
            "White paint must remain dielectric rather than reflect like the surrounding carbon.");
    }
}
