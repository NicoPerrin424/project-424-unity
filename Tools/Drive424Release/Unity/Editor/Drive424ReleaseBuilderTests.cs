using System;
using System.IO;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public class Drive424ReleaseBuilderTests
{
    [TearDown]
    public void RestoreBootstrap()
    {
        Drive424ReleaseBuilder.CreateBaseScene();
    }

    [Test]
    public void BootstrapUsesTheCurrentWorkspaceScriptAndSurvivesReload()
    {
        string path = Drive424ReleaseBuilder.CreateBaseScene();
        Drive424ReleaseBuilder.ValidateBaseScene(path);
        var player = UnityEngine.Object.FindObjectOfType<Drive424Player>();
        Assert.That(player, Is.Not.Null);
        string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(player)));
        Assert.That(File.ReadAllText(path), Does.Contain("guid: " + guid));
    }

    [Test]
    public void MissingBootstrapScriptIsRejectedAndRecreated()
    {
        string path = Drive424ReleaseBuilder.CreateBaseScene();
        var player = UnityEngine.Object.FindObjectOfType<Drive424Player>();
        string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(player)));
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        File.WriteAllText(path, File.ReadAllText(path).Replace(guid, "11111111111111111111111111111111"));
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateBaseScene(path));
        Drive424ReleaseBuilder.ValidateBaseScene(Drive424ReleaseBuilder.CreateBaseScene());
        Assert.That(UnityEngine.Object.FindObjectOfType<Drive424Player>(), Is.Not.Null);
    }

    [Test]
    public void EmptyDisabledAndDuplicateBootstrapsAreRejected()
    {
        string path = Drive424ReleaseBuilder.CreateBaseScene();
        var player = UnityEngine.Object.FindObjectOfType<Drive424Player>();
        player.enabled = false;
        EditorSceneManager.SaveScene(player.gameObject.scene, path);
        Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateBaseScene(path));

        path = Drive424ReleaseBuilder.CreateBaseScene();
        new GameObject("Duplicate").AddComponent<Drive424Player>();
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), path);
        Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateBaseScene(path));

        var empty = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(empty, path);
        Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateBaseScene(path));
    }

    [Test]
    public void RuntimeDataMustBePresentLocalAndMatchTheBuildPlatform()
    {
        string directory = Path.Combine(Path.GetTempPath(), "drive424-runtime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        const string target = "StandaloneWindows64";
        const string settings = "{\"m_buildTarget\":\"StandaloneWindows64\",\"m_DisableCatalogUpdateOnStart\":true,\"m_CatalogLocations\":[{\"m_Keys\":[\"AddressablesMainContentCatalog\"],\"m_InternalId\":\"{UnityEngine.AddressableAssets.Addressables.RuntimePath}/catalog.json\"}]}";
        const string catalog = "{\"m_ResourceProviderData\":[{}],\"m_InternalIds\":[\"test-scene\"]}";
        try {
            Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateRuntimeData(directory, target));
            File.WriteAllText(Path.Combine(directory, "settings.json"), settings);
            Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateRuntimeData(directory, target));
            File.WriteAllText(Path.Combine(directory, "catalog.json"), catalog);
            Drive424ReleaseBuilder.ValidateRuntimeData(directory, target);
            Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateRuntimeData(directory, "StandaloneOSX"));
            File.WriteAllText(Path.Combine(directory, "settings.json"), settings.Replace(":true", ":false"));
            Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateRuntimeData(directory, target));
            File.WriteAllText(Path.Combine(directory, "settings.json"), settings);
            File.WriteAllText(Path.Combine(directory, "catalog.json"), "{}");
            Assert.Throws<InvalidOperationException>(() => Drive424ReleaseBuilder.ValidateRuntimeData(directory, target));
        } finally { Directory.Delete(directory, true); }
    }
}
