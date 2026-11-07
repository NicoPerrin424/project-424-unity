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
}
