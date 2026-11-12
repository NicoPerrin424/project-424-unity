using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Perrinn.Drive424.EditorTools
{
    public static class Drive424CarSettingsExporter
    {
        public const string AssetPath = "Assets/Features/Drive424 Content/424 Car Settings.asset";

        [MenuItem("PERRINN 424/Content/Export car settings", priority = 60)]
        public static void Export()
        {
            var settings = AssetDatabase.LoadAssetAtPath<Drive424CarSettings>(AssetPath);
            if (settings == null) throw new InvalidOperationException("The canonical 424 Car Settings asset is missing.");
            var data = settings.Export();
            string output = Environment.GetEnvironmentVariable("DRIVE424_SETTINGS_OUTPUT");
            if (string.IsNullOrEmpty(output)) output = Path.GetFullPath("Builds/Drive424/Nordschleife/Settings/car-settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(data, true) + "\n");
            if (Environment.GetEnvironmentVariable("DRIVE424_TRACK") != "goodwood")
                Drive424CompetitionExporter.Export();
            Debug.Log("DRIVE424_SETTINGS_EXPORTED version=" + data.settingsVersion);
        }
    }
}
