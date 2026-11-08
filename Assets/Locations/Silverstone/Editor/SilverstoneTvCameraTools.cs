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
    public static readonly Vector3[] RecoveredPositions = {
        new Vector3(169.10402f, 1.6124301f, 243.43303f),
        new Vector3(-186.0314f, 6.517208f, -286.977f),
        new Vector3(-526.3674f, 9.614878f, -243.99767f),
        new Vector3(-592.37f, 9.92f, -426.7f),
        new Vector3(-700.3788f, 11.094697f, -209.41624f),
        new Vector3(-775.69727f, 10.5342455f, -395.15863f),
        new Vector3(-617.06726f, 9.409469f, -559.9478f)
    };

    [MenuItem("PERRINN/Silverstone/Repair TV cameras")]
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

    // Explicit authoring only. Preserve the seven positions recovered from the 2026-05-04
    // Silverstone camera rig; fill missing coverage with static reference-based positions.
    public static void Author()
    {
        EditorSceneManager.OpenScene(SilverstoneCircuitTools.ScenePath);
        var pilot = Object.FindObjectOfType<Autopilot>();
        var lap = pilot.recordedLap;
        if (lap == null || lap.samples.Count < 100 || lap.samples.Count > 10000)
            throw new InvalidOperationException("Expected the bounded Silverstone reference.");
        var rig = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Features/TV Camera Mode/Nordschleife TV Cameras.prefab"));
        PrefabUtility.UnpackPrefabInstance(rig, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        rig.name = "Silverstone TV Cameras";
        foreach (Transform child in rig.transform.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
        var clear = rig.GetComponent<CinemachineClearShot>();
        clear.LookAt = null;
        clear.Follow = null;
        clear.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0);
        clear.m_MinDuration = .2f;
        var positions = new List<Vector3>(RecoveredPositions);
        Physics.SyncTransforms();
        float travelled = 250;
        for (int i = 0; i < lap.samples.Count; i++)
        {
            if (i > 0) travelled += Vector3.Distance(lap.samples[i - 1].position, lap.samples[i].position);
            if (travelled < 200 || positions.Any(p => Vector3.Distance(p, lap.samples[i].position) < 150)) continue;
            travelled = 0;
            if (positions.Count >= 48) throw new InvalidOperationException("TV camera authoring exceeded its bounded camera count.");
            var previous = lap.samples[(i + lap.samples.Count - 20) % lap.samples.Count].position;
            var next = lap.samples[(i + 20) % lap.samples.Count].position;
            var lateral = Vector3.Cross(Vector3.up, (next - previous).normalized);
            Vector3 best = lap.samples[i].position + lateral * 20 + Vector3.up * 12;
            int bestScore = -1;
            foreach (float offset in new[] { 20f, -20f, 32f, -32f })
            foreach (float elevation in new[] { 7f, 12f, 18f })
            {
                var candidate = lap.samples[i].position + lateral * offset + Vector3.up * elevation;
                int score = 0;
                foreach (int step in new[] { -50, -25, 0, 25, 50 })
                {
                    var target = lap.samples[(i + lap.samples.Count + step) % lap.samples.Count].position + Vector3.up * .6f;
                    var direction = target - candidate;
                    if (!Physics.Raycast(candidate, direction.normalized, direction.magnitude - .5f,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) score++;
                }
                if (score > bestScore) { bestScore = score; best = candidate; }
            }
            positions.Add(best);
        }
        var common = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Features/TV Camera Mode/TV Camera.prefab");
        for (int i = 0; i < positions.Count; i++)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(common, rig.transform);
            go.name = "TV Camera " + (i + 1);
            go.transform.position = positions[i];
            var camera = go.GetComponent<CinemachineVirtualCamera>();
            camera.LookAt = null;
            camera.Follow = null;
            camera.Priority = 0;
            camera.m_Lens.NearClipPlane = .1f;
            camera.m_Lens.FarClipPlane = 3000;
            camera.m_Lens.FieldOfView = 40;
            // Keep fixed body position and the shared tracking/noise pipeline.
            PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
            PrefabUtility.RecordPrefabInstancePropertyModifications(go);
        }
        if (!AssetDatabase.IsValidFolder("Assets/Locations/Silverstone/Prefabs"))
            AssetDatabase.CreateFolder("Assets/Locations/Silverstone", "Prefabs");
        PrefabUtility.SaveAsPrefabAsset(rig, PrefabPath);
        Object.DestroyImmediate(rig);
        AssetDatabase.SaveAssets();
        Debug.Log("[Silverstone] Authored " + positions.Count + " fixed TV cameras, preserving seven recovered positions.");
        Repair();
    }
}
