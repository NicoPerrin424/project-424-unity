using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.Initialization;
using UnityEngine.AddressableAssets.ResourceLocators;
using Perrinn.Drive424;
using Perrinn.Drive424.EditorTools;
using System.Security.Cryptography;

public static class Drive424ReleaseBuilder
{
    static bool IsWindows => EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64;
    public static void Build() { BuildRelease(false); }
    public static void BuildContentOnly() { BuildRelease(true); }
    static void BuildRelease(bool contentOnly)
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneOSX && EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64) throw new InvalidOperationException("Only Mac and Windows x64 are supported.");
        string output = Environment.GetEnvironmentVariable("DRIVE424_BUILD_OUTPUT");
        if (string.IsNullOrEmpty(output)) throw new InvalidOperationException("Build output is required.");
        if (Drive424ContentLayoutEditor.TrackId == "le-mans") Perrinn424.EditorTools.LeMansGeometry.Restore();
        string content = Path.Combine(output, "Content/v1"); Directory.CreateDirectory(content);
        var stale = Directory.GetFiles(content);
        if (stale.Length > 256 || stale.Any(path => !new[] { ".bundle", ".json", ".hash" }.Contains(Path.GetExtension(path))))
            throw new InvalidOperationException("Unexpected files in owned content output.");
        foreach (string path in stale) File.Delete(path);
        PlayerSettings.companyName = "PERRINN"; PlayerSettings.productName = "Drive424";
        PlayerSettings.bundleVersion = "0.2.0"; PlayerSettings.runInBackground = true;
        PlayerSettings.defaultScreenWidth = 1440; PlayerSettings.defaultScreenHeight = 900;
        PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
        PlayerSettings.stripEngineCode = false;
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.SetGraphicsAPIs(EditorUserBuildSettings.activeBuildTarget, new[] { IsWindows ? GraphicsDeviceType.Direct3D11 : GraphicsDeviceType.Metal });
        string basePath = CreateBaseScene();
        var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        settings.BuildRemoteCatalog = true; settings.DisableCatalogUpdateOnStartup = true;
        settings.BuildAddressablesWithPlayerBuild = AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
        settings.OverridePlayerVersion = Drive424ContentLayoutEditor.TrackId + "-v1";
        settings.profileSettings.SetValue(settings.activeProfileId, AddressableAssetSettings.kRemoteBuildPath, content);
        settings.profileSettings.SetValue(settings.activeProfileId, AddressableAssetSettings.kRemoteLoadPath, "http://127.0.0.1:42485/content/v1");
        settings.RemoteCatalogBuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
        settings.RemoteCatalogLoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
        if (Environment.GetEnvironmentVariable("DRIVE424_REFRESH_LAYOUT") == "yes") Drive424ContentLayoutEditor.Refresh();
        Drive424Packaging.Configure(settings);
        ProjectConfigData.GenerateBuildLayout = true;
        AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult built);
        if (!string.IsNullOrEmpty(built.Error)) throw new InvalidOperationException(built.Error);
        var catalog = Directory.GetFiles(content, "catalog*.json").Single(path => Path.GetFileName(path) != "catalog.json");
        File.Copy(catalog, Path.Combine(content, "catalog.json"), true);
        var files = Directory.GetFiles(content, "*.bundle");
        long bytes = files.Sum(path => new FileInfo(path).Length) + new FileInfo(catalog).Length;
        if (files.Length + 1 > 64 || bytes > 2L * 1024 * 1024 * 1024) throw new InvalidOperationException("Release exceeds the agreed 2 GiB / 64 file budget.");
        Drive424Packaging.WriteMap(built, output);
        Drive424CarSettingsExporter.Export();
        if (contentOnly) {
            File.WriteAllText(Path.Combine(output, "build-report.json"), "{\"contentBytes\":" + bytes + ",\"files\":" + (files.Length + 1) + "}");
            Debug.Log("DRIVE424_CONTENT_BUILD_OK bytes=" + bytes);
        } else BuildBase(output, basePath, bytes, files.Length + 1);
    }

    public static void BuildBaseOnly()
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_BUILD_OUTPUT");
        if (string.IsNullOrEmpty(output)) throw new InvalidOperationException("Build output is required.");
        PlayerSettings.companyName = "PERRINN"; PlayerSettings.productName = "Drive424";
        PlayerSettings.bundleVersion = "0.2.0"; PlayerSettings.runInBackground = true;
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        if (settings == null)
            throw new InvalidOperationException("Base-only builds require a previously prepared release workspace.");
        // Copied scenes can reference a script GUID from another disposable workspace.
        // Bind the bootstrap to the script imported into this workspace on every build.
        string basePath = CreateBaseScene();
        string runtimeData = Environment.GetEnvironmentVariable("DRIVE424_RUNTIME_DATA");
        if (!string.IsNullOrEmpty(runtimeData)) {
            ValidateRuntimeData(runtimeData, EditorUserBuildSettings.activeBuildTarget.ToString());
            Directory.CreateDirectory(Addressables.BuildPath);
            foreach (string name in new[] { "settings.json", "catalog.json" })
                File.Copy(Path.Combine(runtimeData, name), Path.Combine(Addressables.BuildPath, name), true);
            string link = Path.Combine(runtimeData, "AddressablesLink/link.xml");
            if (File.Exists(link)) {
                Directory.CreateDirectory(Path.Combine(Addressables.BuildPath, "AddressablesLink"));
                File.Copy(link, Path.Combine(Addressables.BuildPath, "AddressablesLink/link.xml"), true);
            }
        }
        settings.BuildAddressablesWithPlayerBuild = AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
        Drive424CarSettingsExporter.Export();
        AssetDatabase.SaveAssets();
        BuildBase(output, basePath, 0, 0);
    }

    internal static string CreateBaseScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var player=new GameObject("Drive 424").AddComponent<Drive424Player>();
        var template=AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/424 Setups/Telemetry/Slip Control.asset");
        if(!template)throw new InvalidOperationException("Missing Slip Control telemetry definition.");
        string json=JsonUtility.ToJson(template);
        if(json.Length>65536 || !json.Contains("SlipControlRegenAuthority"))throw new InvalidOperationException("Incomplete Slip Control telemetry definition.");
        var serialized=new SerializedObject(player);
        serialized.FindProperty("slipControlTelemetryJson").stringValue=json;serialized.ApplyModifiedPropertiesWithoutUndo();
        const string path = "Assets/Drive424Release/Base.unity";
        if (!EditorSceneManager.SaveScene(scene, path))
            throw new InvalidOperationException("Could not save the Drive 424 startup scene.");
        return path;
    }

    internal static void ValidateBaseScene(string path)
    {
        // Check the saved asset that BuildPipeline will actually package.
        var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        var objects = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
        if (objects.Any(item => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject) > 0))
            throw new InvalidOperationException("The Drive 424 startup scene contains a missing script.");
        var players = objects.SelectMany(item => item.GetComponents<Drive424Player>()).ToArray();
        if (players.Length != 1 || !players[0].isActiveAndEnabled)
            throw new InvalidOperationException("The Drive 424 startup scene requires exactly one active player.");
    }

    internal static void ValidateRuntimeData(string directory, string target)
    {
        string settings = Path.Combine(directory, "settings.json"), catalog = Path.Combine(directory, "catalog.json");
        if (!File.Exists(settings) || !File.Exists(catalog)
            || new FileInfo(settings).Length > 1024 * 1024 || new FileInfo(catalog).Length > 1024 * 1024)
            throw new InvalidOperationException("Addressables startup data is missing or oversized. Build content first or supply --runtime-data from a compatible player.");
        var data = JsonUtility.FromJson<ResourceManagerRuntimeData>(File.ReadAllText(settings));
        if (data == null || data.BuildTarget != target || !data.DisableCatalogUpdateOnStartup
            || !data.CatalogLocations.Any(location => location.Keys.Contains(ResourceManagerRuntimeData.kCatalogAddress)
                && location.InternalId == "{UnityEngine.AddressableAssets.Addressables.RuntimePath}/catalog.json"))
            throw new InvalidOperationException("Addressables startup settings must select the local catalog for the current platform.");
        var content = JsonUtility.FromJson<ContentCatalogData>(File.ReadAllText(catalog));
        if (content == null || content.ResourceProviderData == null || content.ResourceProviderData.Count == 0
            || content.InternalIds == null || content.InternalIds.Length == 0)
            throw new InvalidOperationException("The Addressables startup catalog is incomplete.");
    }

    static void BuildBase(string output, string basePath, long bytes, int fileCount)
    {
        ValidateBaseScene(basePath);
        ValidateRuntimeData(Addressables.BuildPath, EditorUserBuildSettings.activeBuildTarget.ToString());
        PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
        string player = Path.Combine(output, IsWindows ? "Player/Drive424.exe" : "Player/Drive424.app"); Directory.CreateDirectory(Path.GetDirectoryName(player));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { basePath }, locationPathName = player, target = EditorUserBuildSettings.activeBuildTarget, options = BuildOptions.None });
        if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Base player build failed.");
        string streaming = IsWindows ? Path.Combine(output, "Player/Drive424_Data/StreamingAssets/aa")
            : Path.Combine(player, "Contents/Resources/Data/StreamingAssets/aa");
        ValidateRuntimeData(streaming, EditorUserBuildSettings.activeBuildTarget.ToString());
        File.WriteAllLines(Path.Combine(output, "base-track-references.txt"), report.packedAssets.SelectMany(asset => asset.contents).Where(asset => asset.sourceAssetPath.StartsWith("Assets/Locations/")).Select(asset => asset.sourceAssetPath + " " + asset.packedSize));
        if (report.packedAssets.SelectMany(asset => asset.contents).Any(asset => asset.sourceAssetPath.StartsWith("Assets/Locations/") && (asset.sourceAssetPath.EndsWith(".fbx") || asset.sourceAssetPath.EndsWith(".unity") || asset.sourceAssetPath.EndsWith(".prefab"))))
            throw new InvalidOperationException("Track geometry unexpectedly included in the base application.");
        File.WriteAllText(Path.Combine(output, "build-report.json"), "{\"contentBytes\":" + bytes + ",\"files\":" + fileCount + ",\"baseBytes\":" + report.summary.totalSize + "}");
        string assembly = IsWindows ? Path.Combine(output, "Player/Drive424_Data/Managed/Assembly-CSharp.dll") : Path.Combine(player, "Contents/Resources/Data/Managed/Assembly-CSharp.dll");
        string digest;
        using (var sha = SHA256.Create()) using (var input = File.OpenRead(assembly))
            digest = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        File.WriteAllText(Path.Combine(output, "Player/content-api.json"), "{\"contentApi\":2,\"referenceApi\":1,\"recordingSessionApi\":2,\"referenceFallbackApi\":1,\"referenceBenchmarkApi\":1,\"driverAppearanceApi\":1,\"carSetupApi\":5,\"carSetupMenuApi\":1,\"gameRadioApi\":1,\"diagnosticsApi\":1,\"pairSessionApi\":1,\"liveSessionApi\":1,\"sessionRecoveryApi\":1,\"recordingReplayApi\":1,\"pairAppearanceApi\":1,\"settingsSchema\":1,\"tracks\":[\"nordschleife\",\"silverstone\",\"le-mans\",\"spa-francorchamps\",\"goodwood\"],\"assemblySha256\":\"" + digest + "\"}");
        Debug.Log("DRIVE424_RELEASE_BUILD_OK contentBytes=" + bytes + " files=" + fileCount + " baseBytes=" + report.summary.totalSize);
    }
}
