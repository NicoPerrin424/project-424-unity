using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using Perrinn.Drive424;
using Perrinn.Drive424.EditorTools;

public static class Drive424Packaging
{
    public static void Configure(AddressableAssetSettings settings, bool bootstrap = false)
    {
        var layout = AssetDatabase.LoadAssetAtPath<Drive424ContentLayout>(Drive424ContentLayoutEditor.AssetPath);
        var assigned = Drive424ContentLayoutEditor.Validate(layout);
        string[] owners = Drive424ContentLayoutEditor.Owners.Concat(new[] { Drive424ContentLayoutEditor.SessionOwner }).ToArray();
        foreach (string owner in owners)
        {
            var group = settings.FindGroup(owner);
            if (group == null && bootstrap)
                group = settings.CreateGroup(owner, false, false, false, null, typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
            if (group == null) throw new InvalidOperationException("Missing retained Addressables identity: " + owner);
            foreach (var entry in group.entries.ToArray()) settings.RemoveAssetEntry(entry.guid);
            var schema = group.GetSchema<BundledAssetGroupSchema>();
            schema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
            schema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
            schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogether;
            schema.BundleNaming = BundledAssetGroupSchema.BundleNamingStyle.AppendHash;
            schema.RetryCount = 0; schema.Timeout = 60;
            schema.UseAssetBundleCrc = true; schema.UseAssetBundleCrcForCachedBundles = true;
        }
        foreach (var group in settings.groups.Where(group => group != null).ToArray())
        {
            if (owners.Contains(group.Name)) continue;
            if (group.GetSchema<BundledAssetGroupSchema>() != null) {
                if (bootstrap) settings.RemoveGroup(group);
                else throw new InvalidOperationException("Unexpected bundled group: " + group.Name);
            }
        }
        foreach (var pair in assigned.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            string guid = AssetDatabase.AssetPathToGUID(pair.Key);
            settings.CreateOrMoveEntry(guid, settings.FindGroup(pair.Value)).address = guid;
        }
        var session = settings.FindGroup(Drive424ContentLayoutEditor.SessionOwner);
        settings.DefaultGroup = session;
        settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(Drive424ContentLayoutEditor.ScenePath), session).address = Drive424ContentLayoutEditor.TrackId + "-v1";
        settings.ShaderBundleNaming = ShaderBundleNaming.Custom;
        settings.ShaderBundleCustomNaming = "drive424-shared-shaders";
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
    }

    // One-time generation in an owned disposable project. Retain the resulting .asset/.meta graph in Tools.
    public static void Bootstrap()
    {
        if (!File.Exists(".drive424-build-copy")) throw new InvalidOperationException("Bootstrap requires a disposable build copy.");
        Drive424ContentLayoutEditor.Refresh();
        Configure(AddressableAssetSettingsDefaultObject.GetSettings(true), true);
    }

    [Serializable] public sealed class BundleMap { public int layoutVersion = 1; public Bundle[] files; }
    [Serializable] public sealed class Bundle { public string path; public string owner; }
    public static void WriteMap(AddressablesPlayerBuildResult built, string output)
    {
        string content = Path.GetFullPath(Path.Combine(output, "Content/v1")) + Path.DirectorySeparatorChar;
        var bundles = built.AssetBundleBuildResults.Where(bundle => Path.GetFullPath(bundle.FilePath).StartsWith(content, StringComparison.Ordinal)).ToArray();
        var owners = Drive424ContentLayoutEditor.Owners.Concat(new[] { Drive424ContentLayoutEditor.SessionOwner }).ToArray();
        if (bundles.Length == 0 || bundles.Any(bundle => bundle.SourceAssetGroup == null || !owners.Contains(bundle.SourceAssetGroup.Name)))
            throw new InvalidOperationException("Unclassified remote bundle.");
        var map = new BundleMap { files = new[] { new Bundle { path = "v1/catalog.json", owner = Drive424ContentLayoutEditor.SessionOwner } }
            .Concat(bundles.Select(bundle => new Bundle { path = "v1/" + Path.GetFileName(bundle.FilePath), owner = bundle.SourceAssetGroup.Name }))
            .OrderBy(bundle => bundle.path, StringComparer.Ordinal).ToArray() };
        if (map.files.Length > 63 || map.files.Select(bundle => bundle.path).Distinct().Count() != map.files.Length
            || Drive424ContentLayoutEditor.Owners.Any(owner => !map.files.Any(file => file.owner == owner)))
            throw new InvalidOperationException("Incomplete or excessive bundle ownership map.");
        File.WriteAllText(Path.Combine(output, "bundle-ownership.json"), JsonUtility.ToJson(map, true) + "\n");
    }
}
