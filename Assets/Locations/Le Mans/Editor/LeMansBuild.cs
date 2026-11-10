using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Perrinn424.EditorTools
{
    public static class LeMansBuild
    {
        [MenuItem("PERRINN 424/Circuits/Le Mans/Build player for current platform", priority = 120)]
        public static void BuildCurrentTarget()
        {
            LeMansGeometry.Restore();
            var target = EditorUserBuildSettings.activeBuildTarget;
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
                throw new InvalidOperationException("Install Unity 2021 build support for " + target + " in Unity Hub.");
            string name;
            switch (target)
            {
                case BuildTarget.StandaloneOSX: name = "PERRINN424-LeMans.app"; break;
                case BuildTarget.StandaloneWindows64: name = "PERRINN424-LeMans.exe"; break;
                case BuildTarget.StandaloneLinux64: name = "PERRINN424-LeMans"; break;
                default: throw new InvalidOperationException("Select a desktop platform in Build Settings first.");
            }
            string directory = Path.Combine("Builds", "LeMans", target.ToString());
            Directory.CreateDirectory(directory);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { SetupLeMansScene.PlayableScenePath },
                locationPathName = Path.Combine(directory, name),
                target = target,
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Le Mans build failed: " + report.summary.result);
            Debug.Log("[LeMans2021] Player built: " + Path.Combine(directory, name));
        }
    }
}
