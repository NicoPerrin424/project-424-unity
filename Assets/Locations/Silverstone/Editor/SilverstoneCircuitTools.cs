using System;
using System.Linq;
using System.IO;
using UnityEditor.Build.Reporting;
using Cinemachine;
using Perrinn424.AutopilotSystem;
using Perrinn424.TrackMapSystem;
using Perrinn424.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;

public static class SilverstoneCircuitTools
{
    public const string ScenePath = "Assets/Scenes/424 Silverstone Scene.unity";
    public const string LapPath = "Assets/Replays/2026-02-15 19.23.01 UTC 01.29.190 ideal_autopilot.asset";

    [MenuItem("PERRINN 424/Circuits/Silverstone/Repair scene bindings", priority = 100)]
    public static void Repair()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Exit Play Mode before repairing saved scene bindings.");
        var scene = EditorSceneManager.OpenScene(ScenePath);
        var car = Object.FindObjectOfType<VehicleBase>();
        if (car == null) throw new Exception("Missing car");
        // Remove only overrides/additions belonging to the replaced HUD. Reverting
        // a nested instance in a scene can reset the outer car's circuit settings.
        foreach (var added in PrefabUtility.GetAddedGameObjects(car.gameObject).ToArray())
            if (IsInOnboardDisplay(added.instanceGameObject.transform))
                Object.DestroyImmediate(added.instanceGameObject);
        var modifications = PrefabUtility.GetPropertyModifications(car.gameObject) ?? new PropertyModification[0];
        PrefabUtility.SetPropertyModifications(car.gameObject, modifications.Where(modification =>
        {
            if (modification.target == null) return false;
            var component = modification.target as Component;
            var gameObject = modification.target as GameObject;
            var transform = component != null ? component.transform : gameObject != null ? gameObject.transform : null;
            return transform == null || !IsInOnboardDisplay(transform);
        }).ToArray());
        car.name = "PERRINN 424 Silverstone";
        var timer = Object.FindObjectOfType<LapTimer>();
        if (timer == null || timer.sectors != 3) throw new Exception("Expected Silverstone's three-sector timer");
        var autopilot = car.GetComponentInChildren<Autopilot>(true);
        autopilot.recordedLap = AssetDatabase.LoadAssetAtPath<RecordedLap>(LapPath);
        var pilot = new SerializedObject(autopilot);
        pilot.FindProperty("timer").objectReferenceValue = timer;
        pilot.FindProperty("autoStart").boolValue = false;
        pilot.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(autopilot);
        var mapData = AssetDatabase.LoadAssetAtPath<TrackMapData>(
            "Assets/Features/Track Map/Scripts/Runtime/Silverstone TrackMap.asset");
        foreach (var root in scene.GetRootGameObjects())
        foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour == null) continue;
            var serialized = new SerializedObject(behaviour);
            var property = serialized.GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                if (property.type.Contains("LapTimer")) property.objectReferenceValue = timer;
                if (property.type == "PPtr<$Autopilot>" || property.type == "PPtr<Autopilot>" ||
                    property.type == "PPtr<$BaseAutopilot>" || property.type == "PPtr<BaseAutopilot>")
                    property.objectReferenceValue = autopilot;
            }
            if (behaviour is TrackMapUI)
            {
                serialized.FindProperty("data").objectReferenceValue = mapData;
                var references = serialized.FindProperty("traformTrackReferences");
                for (int i = 0; i < references.arraySize; ++i)
                {
                    var world = references.GetArrayElementAtIndex(i).FindPropertyRelative("world");
                    // The scene's old HUD marker may reference a removed object.
                    if (world.objectReferenceValue == null) world.objectReferenceValue = car.transform;
                }
                behaviour.GetComponent<Image>().sprite = mapData.map;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
        }
        // Keep master cockpit transforms wherever Silverstone inherited a local
        // override from the former body; the circuit spawn is deliberately retained.
        foreach (var transform in car.GetComponentsInChildren<Transform>(true))
        {
            if (transform.name != "Driver view" && transform.name != "Driver") continue;
            var source = PrefabUtility.GetCorrespondingObjectFromSource(transform);
            if (source != null)
            {
                transform.localPosition = source.localPosition;
                transform.localRotation = source.localRotation;
                PrefabUtility.RecordPrefabInstancePropertyModifications(transform);
            }
        }
        var rowPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Features/UI Design/Content/Lap Row 3 sectors.prefab").GetComponent<LapRow>();
        foreach (var table in Object.FindObjectsOfType<LapTimeTable>(true))
        {
            var serialized = new SerializedObject(table);
            serialized.FindProperty("sectorCount").intValue = 3;
            serialized.FindProperty("lapUIPrefab").objectReferenceValue = rowPrefab;
            var idealProperty = serialized.FindProperty("idealLapRow");
            var oldIdeal = idealProperty.objectReferenceValue as LapRow;
            if (oldIdeal != null && new SerializedObject(oldIdeal).FindProperty("timeCells").arraySize != 5)
            {
                var row = (GameObject)PrefabUtility.InstantiatePrefab(rowPrefab.gameObject, oldIdeal.transform.parent);
                row.name = "Ideal Lap 3 sectors";
                var from = (RectTransform)oldIdeal.transform;
                var to = (RectTransform)row.transform;
                to.anchorMin = from.anchorMin;
                to.anchorMax = from.anchorMax;
                to.pivot = from.pivot;
                to.sizeDelta = from.sizeDelta;
                to.anchoredPosition3D = from.anchoredPosition3D;
                to.localRotation = from.localRotation;
                to.localScale = from.localScale;
                to.SetSiblingIndex(from.GetSiblingIndex());
                oldIdeal.gameObject.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(oldIdeal.gameObject);
                idealProperty.objectReferenceValue = row.GetComponent<LapRow>();
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(table);
        }
        var cameraController = GameObject.Find("PERRINN Camera Controller Nordschleife");
        if (cameraController != null) cameraController.name = "PERRINN Camera Controller Silverstone";
        var tvCameras = GameObject.Find("Nordschleife TV Cameras");
        Perrinn424.EditorTools.CircuitAltitudeTools.Apply(car.GetComponentInChildren<Perrinn424Aerodynamics>(true), "silverstone");
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        SilverstoneTvCameraTools.Repair();
        Debug.Log("[Silverstone] Repaired scene with master car, Silverstone reference and three-sector timing.");
    }
    static bool IsInOnboardDisplay(Transform transform)
    {
        for (var parent = transform; parent != null; parent = parent.parent)
            if (parent.name == "Onboard VR Display" || parent.name == "Onboard VR UI") return true;
        return false;
    }

    public static void Preview()
    {
        EditorSceneManager.OpenScene(ScenePath);
        var car = Object.FindObjectOfType<VehicleBase>();
        var cameraObject = new GameObject("Silverstone preview camera", typeof(Camera));
        var camera = cameraObject.GetComponent<Camera>();
        camera.transform.position = car.transform.TransformPoint(new Vector3(5, 2.4f, 6));
        camera.transform.LookAt(car.transform.position + Vector3.up * .6f);
        camera.fieldOfView = 55;
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 10000;
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.allowHDR = true;
        Render(camera, "/private/tmp/silverstone-preview.png");
        camera.transform.position = car.transform.TransformPoint(Perrinn424CadDriverPose.NewEye);
        camera.transform.rotation = car.transform.rotation;
        camera.fieldOfView = 70;
        Render(camera, "/private/tmp/silverstone-cockpit.png");
        Object.DestroyImmediate(cameraObject);
    }

    static void Render(Camera camera, string path)
    {
        var target = new RenderTexture(1440, 900, 24);
        var pixels = new Texture2D(1440, 900, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        pixels.ReadPixels(new Rect(0, 0, 1440, 900), 0, 0);
        pixels.Apply();
        File.WriteAllBytes(path, pixels.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = previous;
        Object.DestroyImmediate(pixels);
        Object.DestroyImmediate(target);
        Debug.Log("[Silverstone] Preview saved: " + path);
    }

    public static void BuildMac()
    {
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = "/private/tmp/silverstone-player/PERRINN424-Silverstone.app",
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new Exception("Silverstone player build failed: " + report.summary.result);
        Debug.Log("[Silverstone] Player build succeeded: " + report.summary.totalSize + " bytes.");
    }

}
