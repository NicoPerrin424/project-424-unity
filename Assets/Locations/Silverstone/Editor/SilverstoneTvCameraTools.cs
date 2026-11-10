using System;
using System.Collections.Generic;
using System.Linq;
using Cinemachine;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Authors fixed circuit cameras once; no reference scanning runs in the player.</summary>
public static class SilverstoneTvCameraTools
{
    const string PrefabPath = "Assets/Locations/Silverstone/Prefabs/Silverstone TV Cameras.prefab";
    [MenuItem("PERRINN 424/Circuits/Silverstone/Repair TV cameras", priority = 101)]
    public static void Repair()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Exit Play Mode before repairing TV cameras.");
        var scene = EditorSceneManager.OpenScene(SilverstoneCircuitTools.ScenePath);
        var controller = Object.FindObjectOfType<CameraController>();
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        if (!controller || !car) throw new InvalidOperationException("Missing Silverstone driving camera or car.");
        var old = Object.FindObjectsOfType<CinemachineClearShot>().Single();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (!prefab) throw new InvalidOperationException("Missing authored Silverstone TV camera prefab.");
        bool correct = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(old) == PrefabPath
            && old.transform.parent == controller.transform;
        var rig = correct ? old.gameObject : (GameObject)PrefabUtility.InstantiatePrefab(prefab, controller.transform);
        rig.transform.localPosition = Vector3.zero;
        rig.transform.localRotation = Quaternion.identity;
        rig.transform.localScale = Vector3.one;
        var com = car.transform.Find("CoM") ?? car.transform;
        rig.GetComponent<CinemachineClearShot>().LookAt = com;
        var director = rig.GetComponent<SilverstoneBroadcastDirector>();
        if (director)
        {
            director.reference = Object.FindObjectOfType<Autopilot>().recordedLap;
            director.target = com;
            director.output = controller.tvCameraSystem.GetComponent<CinemachineBrain>();
            PrefabUtility.RecordPrefabInstancePropertyModifications(director);
        }
        foreach (var camera in rig.GetComponentsInChildren<CinemachineVirtualCamera>(true))
        {
            camera.LookAt = com;
            PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
        }
        PrefabUtility.RecordPrefabInstancePropertyModifications(rig.GetComponent<CinemachineClearShot>());
        if (!correct)
        {
            // Unpack only the legacy controller instance; keep the shared prefab and car intact.
            if (PrefabUtility.IsPartOfPrefabInstance(old.gameObject))
                PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(old.gameObject),
                    PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            Object.DestroyImmediate(old.gameObject);
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
    }

    public static void Author() { SilverstoneBroadcastDraft.Author(); }
}
