using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Perrinn.Drive424;

namespace Perrinn424.EditorTools
{
    /// <summary>Editor-only sample identity. Never writes profile data or enters a player build.</summary>
    [InitializeOnLoad]
    public static class Drive424DriverPreview
    {
        const string Setting = "Perrinn424.DriverNamePreview";
        const string Menu = "PERRINN 424/Simulation/Show placeholder driver name";
        static Drive424DriverLabel preview;
        static bool Enabled => SessionState.GetBool(Setting, true);

        static Drive424DriverPreview()
        {
            EditorApplication.playModeStateChanged += state => {
                if (state == PlayModeStateChange.EnteredPlayMode) EditorApplication.delayCall += Attach;
                if (state == PlayModeStateChange.ExitingPlayMode) preview = null;
            };
            SceneManager.sceneLoaded += (scene, mode) => { if (EditorApplication.isPlaying) EditorApplication.delayCall += Attach; };
            EditorApplication.delayCall += Attach;
        }

        [MenuItem(Menu, priority = 12)]
        static void Toggle()
        {
            SessionState.SetBool(Setting, !Enabled);
            if (!Enabled && preview) UnityEngine.Object.DestroyImmediate(preview);
            if (Enabled) Attach();
        }
        [MenuItem(Menu, true, 12)]
        static bool Validate() { UnityEditor.Menu.SetChecked(Menu, Enabled); return true; }

        static void Attach()
        {
            if (!Enabled || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
            var car = UnityEngine.Object.FindObjectsOfType<Perrinn424CarController>().FirstOrDefault();
            if (!car) return;
            var existing = car.GetComponent<Drive424DriverLabel>();
            // A real paired identity always takes precedence over this Editor-owned sample.
            if (existing && existing == preview) return;
            if (existing && (existing.hideFlags & HideFlags.DontSaveInEditor) == 0) return;
            preview = existing ? existing : car.gameObject.AddComponent<Drive424DriverLabel>();
            preview.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            preview.Initialize(car.transform, new Drive424AppearanceData {
                version = 1, accountUid = "editor-preview", displayName = "Nico", colourId = "white"
            });
        }

    }
}
