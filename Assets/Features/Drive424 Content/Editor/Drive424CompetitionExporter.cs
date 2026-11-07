using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Perrinn424;

namespace Perrinn.Drive424.EditorTools
{
    public static class Drive424CompetitionExporter
    {
        [Serializable] sealed class Definitions { public Drive424Competition nordschleife, silverstone; }

        [MenuItem("PERRINN/Drive 424/Export Competition Definition")]
        public static void Export()
        {
            string track = Environment.GetEnvironmentVariable("DRIVE424_TRACK") ?? "nordschleife";
            var definitions = JsonUtility.FromJson<Definitions>(File.ReadAllText("Assets/Features/Drive424 Content/competition-definitions.json"));
            var competition = track == "nordschleife" ? definitions.nordschleife : track == "silverstone" ? definitions.silverstone
                : throw new InvalidOperationException("Unknown competition circuit.");
            string sceneName = track == "nordschleife" ? "Nordschleife" : "Silverstone";
            string scenePath = "Assets/Scenes/424 " + sceneName + " Scene.unity";
            var scene = SceneManager.GetSceneByPath(scenePath);
            bool opened = !scene.IsValid() || !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            if (scene.isDirty) throw new InvalidOperationException("Save the official driving scene before export.");
            try
            {
                var car = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Perrinn424CarController>(true)).Single();
                var setup = new Drive424OfficialSetup { runtimeSetup = new Perrinn424RuntimeSetup.Setup(),
                    reverseGearLimiter = AssetDatabase.LoadAssetAtPath<Drive424CarSettings>(Drive424CarSettingsExporter.AssetPath).Export().reverseGearLimiter };
                if (!Perrinn424RuntimeSetup.CaptureSetup(car, setup.runtimeSetup)) throw new InvalidOperationException("Official setup could not be captured.");
                setup.Validate();
                competition.setupJson = JsonUtility.ToJson(setup);
                competition.setupFingerprint = Drive424Competition.Hash(competition.setupJson);
                competition.id = competition.Identity();
                competition.Validate();
                string settings = Environment.GetEnvironmentVariable("DRIVE424_SETTINGS_OUTPUT")
                    ?? Path.GetFullPath("Builds/Drive424/" + sceneName + "/Settings/car-settings.json");
                string output = Path.Combine(Path.GetDirectoryName(settings), "competition.json");
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllText(output, JsonUtility.ToJson(competition, true) + "\n");
            }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
