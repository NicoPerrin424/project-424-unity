using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Perrinn.Drive424.EditorTools
{
    public static class Drive424ContentLayoutEditor
    {
        public static string TrackId {
            get {
                string track = Environment.GetEnvironmentVariable("DRIVE424_TRACK") ?? "nordschleife";
                if (track != "nordschleife" && track != "silverstone" && track != "le-mans" && track != "spa-francorchamps" && track != "goodwood") throw new InvalidOperationException("Unsupported circuit.");
                return track;
            }
        }
        public static string TrackName => TrackId == "spa-francorchamps" ? "Spa" : TrackId == "goodwood" ? "Goodwood" : TrackId == "le-mans" ? "Le Mans" : TrackId == "silverstone" ? "Silverstone" : "Nordschleife";
        public static string AssetPath => "Assets/Features/Drive424 Content/" + TrackName + " Content Layout.asset";
        public static string ScenePath => "Assets/Scenes/424 " + TrackName + " Scene.unity";
        public static string SessionOwner => "session-424-" + TrackId;
        public static string[] Owners => new[] { "car-424-geometry", "car-424-textures", TrackId + "-geometry", TrackId + "-textures" };

        public static string GraphicsOwner(string path)
        {
            Type type = AssetDatabase.GetMainAssetTypeAtPath(path);
            bool texture = type != null && (typeof(Texture).IsAssignableFrom(type) || type == typeof(Sprite));
            bool graphics = texture || type == typeof(Material) || type == typeof(Mesh) || type == typeof(AnimationClip)
                || type == typeof(Shader) || (type == typeof(GameObject) && !path.EndsWith(".prefab", StringComparison.Ordinal));
            if (!graphics) return null;
            if (path.StartsWith("Assets/424 3D Model/", StringComparison.Ordinal)) return texture ? Owners[1] : Owners[0];
            if (path.StartsWith("Assets/Locations/" + TrackName + "/", StringComparison.Ordinal)) return texture ? Owners[3] : Owners[2];
            return null;
        }

        [MenuItem("PERRINN 424/Content/Layouts/Validate", priority = 81)]
        public static void ValidateAuthored()
        {
            Validate(AssetDatabase.LoadAssetAtPath<Drive424ContentLayout>(AssetPath));
            Debug.Log("Drive 424 content ownership is valid.");
        }

        public static Dictionary<string, string> Validate(Drive424ContentLayout layout)
        {
            if (layout == null || layout.layoutVersion != 1 || layout.carId != "424" || layout.trackId != TrackId
                || AssetDatabase.GetAssetPath(layout.scene) != ScenePath || layout.groups == null || layout.groups.Length != Owners.Length)
                throw new InvalidOperationException("Unsupported Drive 424 content layout.");
            var dependencies = new HashSet<string>(AssetDatabase.GetDependencies(ScenePath, true));
            if (dependencies.Count > 4096) throw new InvalidOperationException("Scene dependency audit exceeds 4096 assets.");
            var assigned = new Dictionary<string, string>(StringComparer.Ordinal);
            var owners = new HashSet<string>();
            foreach (var group in layout.groups)
            {
                if (group == null || !Owners.Contains(group.owner) || !owners.Add(group.owner) || group.assets == null
                    || group.assets.Length == 0 || group.assets.Length > 4096)
                    throw new InvalidOperationException("Missing, duplicate or unsupported graphics group.");
                foreach (var asset in group.assets)
                {
                    string path = AssetDatabase.GetAssetPath(asset);
                    if (asset == null || !dependencies.Contains(path) || GraphicsOwner(path) != group.owner || assigned.ContainsKey(path))
                        throw new InvalidOperationException("Invalid or duplicate ownership: " + path);
                    assigned.Add(path, group.owner);
                }
            }
            var expected = dependencies.Where(path => GraphicsOwner(path) != null).ToArray();
            if (expected.Length != assigned.Count || expected.Any(path => !assigned.ContainsKey(path)))
                throw new InvalidOperationException("Unassigned graphics dependency; update the Inspector content layout explicitly.");
            foreach (string path in dependencies)
            {
                if (path.StartsWith("Assets/Locations/", StringComparison.Ordinal) && !path.StartsWith("Assets/Locations/" + TrackName + "/", StringComparison.Ordinal)
                    && (AssetImporter.GetAtPath(path) is ModelImporter || path.EndsWith(".unity", StringComparison.Ordinal) || path.EndsWith(".prefab", StringComparison.Ordinal)))
                    throw new InvalidOperationException("Foreign circuit geometry: " + path);
            }
            foreach (var pair in assigned)
            {
                bool car = pair.Value.StartsWith("car-", StringComparison.Ordinal);
                foreach (string dependency in AssetDatabase.GetDependencies(pair.Key, true))
                {
                    bool forbidden = car ? dependency.StartsWith("Assets/Locations/", StringComparison.Ordinal) || dependency.StartsWith("Assets/Replays/", StringComparison.Ordinal)
                        : dependency.StartsWith("Assets/424 3D Model/", StringComparison.Ordinal);
                    if (forbidden) throw new InvalidOperationException("Cross-owner graphics dependency: " + pair.Key + " -> " + dependency);
                }
            }
            return assigned;
        }

        // Explicit authoring action, never run implicitly by the release builder.
        [MenuItem("PERRINN 424/Content/Layouts/Create or refresh", priority = 80)]
        public static void Refresh()
        {
            var layout = AssetDatabase.LoadAssetAtPath<Drive424ContentLayout>(AssetPath);
            if (layout == null) {
                layout = ScriptableObject.CreateInstance<Drive424ContentLayout>();
                AssetDatabase.CreateAsset(layout, AssetPath);
            }
            layout.trackId = TrackId;
            layout.scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            var dependencies = AssetDatabase.GetDependencies(ScenePath, true);
            if (dependencies.Length > 4096) throw new InvalidOperationException("Scene dependency audit exceeds 4096 assets.");
            layout.groups = Owners.Select(owner => new Drive424ContentLayout.ContentGroup {
                owner = owner, assets = dependencies.Where(path => GraphicsOwner(path) == owner).OrderBy(path => path, StringComparer.Ordinal)
                    .Select(AssetDatabase.LoadMainAssetAtPath).ToArray()
            }).ToArray();
            Validate(layout);
            EditorUtility.SetDirty(layout);
            AssetDatabase.SaveAssets();
        }
    }
}
