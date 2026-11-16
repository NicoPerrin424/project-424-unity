using System;
using System.Collections.Generic;
using Object = UnityEngine.Object;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Perrinn424.TrackMapSystem;
using Perrinn424.UI;
using Perrinn424.AutopilotSystem;
using Perrinn424.LeMans;

namespace Perrinn424.EditorTools
{
    public static class SetupLeMansScene
    {
        public const string PlayableScenePath = "Assets/Scenes/424 Le Mans Scene.unity";

        [MenuItem("PERRINN 424/Circuits/Le Mans/Rebuild scenes from official car", priority = 101)]
        public static void RebuildScenes()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity", OpenSceneMode.Single);
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), PlayableScenePath);
            var location = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            EditorSceneManager.SaveScene(location, "Assets/Locations/Le Mans/Le Mans Location Scene.unity");
            Setup();
        }

        [MenuItem("PERRINN 424/Circuits/Le Mans/Set up existing scenes", priority = 100)]
        public static void Setup()
        {
            SetupLocationScene();
            SetupMainPlayableScene();
        }

        public static void SetupMainPlayableScene()
        {
            string scenePath = "Assets/Scenes/424 Le Mans Scene.unity";
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            // 1. Clean old/placeholder objects
            string[] toRemove = new string[] {
                "Nordschleife Graphics",
                "Nordschleife Physics",
                "Nordschleife Timing",
                "Nordschleife Ground Materials",
                "Nordschleife TV Cameras",
                "Le Mans TV Cameras",
                "Le Mans Ground Materials",
                "Le Mans Track",
                "Le Mans Environment",
                "MiniGForceTrackerUI",
                "GForceTrackerCanvas",
            };

            foreach (string name in toRemove)
            {
                GameObject go = GameObject.Find(name);
                if (go != null)
                {
                    // Unity 2021 cannot remove inherited children from a prefab instance.
                    // Only unpack the containing scene rig when a track object is nested.
                    if (PrefabUtility.IsPartOfPrefabInstance(go))
                        PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(go),
                            PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    Debug.Log("[LeMans] Removing previous circuit object: " + name);
                    Object.DestroyImmediate(go);
                }
            }

            // 2. Build full modular Le Mans Track and Environment
            GameObject trackRoot = BuildModularTrack();
            GameObject envRoot = BuildEnvironment();

            // 3. Ensure Ground Materials Manager
            EnsureGroundMaterials();

            // 4. Ensure Le Mans Timing triggers
            GameObject timing = GameObject.Find("Le Mans Timing");
            if (timing != null) Object.DestroyImmediate(timing);

            GameObject timingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Locations/Le Mans/Prefabs/Le Mans Timing.prefab");
            if (timingPrefab != null)
            {
                timing = (GameObject)PrefabUtility.InstantiatePrefab(timingPrefab);
                timing.name = "Le Mans Timing";
                timing.transform.position = Vector3.zero;
                timing.transform.rotation = Quaternion.identity;
            }

            // 5. Start on the racing trajectory before the final Ford chicanes.
            GameObject car = GameObject.Find("PERRINN 424 Le Mans");
            if (car == null) car = GameObject.Find("PERRINN 424 Nordschleife");

            if (car != null)
            {
                car.name = "PERRINN 424 Le Mans";
                var trackLimits = new SerializedObject(car.GetComponent<Perrinn424CollisionPenalty>());
                trackLimits.FindProperty("trackLimitsSurface").objectReferenceValue = trackRoot.transform.Find("Road");
                trackLimits.FindProperty("trackLimitsColliderPrefix").stringValue = "";
                trackLimits.ApplyModifiedPropertiesWithoutUndo();
                Rigidbody rb = car.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                    rb.interpolation = RigidbodyInterpolation.Interpolate;
                }

                // Attach and configure FIA WEC Pit Speed Limiter (80 km/h active in pit)
                LeMansPitLimiter pitLimiter = car.GetComponent<LeMansPitLimiter>();
                if (pitLimiter == null) pitLimiter = car.AddComponent<LeMansPitLimiter>();
                pitLimiter.pitSpeedLimitKph = 80.0f;
                pitLimiter.pitLimiterActive = false;
                pitLimiter.autoPitDetection = true;
                pitLimiter.showHUD = false;

                RemoveNordschleifeSegments(car);
                EditorUtility.SetDirty(car);
            }

            // 6. UI Track Map data binding and Vehicle Tracking
            TrackMapData leMansTrackMapData = AssetDatabase.LoadAssetAtPath<TrackMapData>("Assets/Features/Track Map/Scripts/Runtime/Le Mans TrackMap.asset");
            TrackMapUI[] trackMaps = Object.FindObjectsOfType<TrackMapUI>(true);
            foreach (TrackMapUI tm in trackMaps)
            {
                SerializedObject so = new SerializedObject(tm);
                SerializedProperty dataProp = so.FindProperty("data");
                if (dataProp != null && leMansTrackMapData != null)
                {
                    dataProp.objectReferenceValue = leMansTrackMapData;
                }

                SerializedProperty refsProp = so.FindProperty("traformTrackReferences");
                if (refsProp != null && refsProp.arraySize > 0 && car != null)
                {
                    SerializedProperty carRef = refsProp.GetArrayElementAtIndex(0).FindPropertyRelative("world");
                    if (carRef != null) carRef.objectReferenceValue = car.transform;

                    if (refsProp.arraySize > 1 && timing != null)
                    {
                        Transform startLine = timing.transform.Find("StartLine");
                        SerializedProperty slRef = refsProp.GetArrayElementAtIndex(1).FindPropertyRelative("world");
                        if (slRef != null && startLine != null) slRef.objectReferenceValue = startLine;
                    }
                }
                so.ApplyModifiedProperties();
                var image = tm.GetComponent<UnityEngine.UI.Image>();
                if (image != null)
                {
                    var imageData = new SerializedObject(image);
                    imageData.FindProperty("m_Sprite").objectReferenceValue = leMansTrackMapData.map;
                    imageData.ApplyModifiedProperties();
                }
            }

            // 6b. UI Circuit Name text
            UnityEngine.UI.Text[] circuitTexts = Object.FindObjectsOfType<UnityEngine.UI.Text>(true);
            foreach (UnityEngine.UI.Text ct in circuitTexts)
            {
                if (ct.gameObject.name == "Circuit Name")
                {
                    SerializedObject so = new SerializedObject(ct);
                    SerializedProperty textProp = so.FindProperty("m_Text");
                    if (textProp != null)
                    {
                        textProp.stringValue = "Circuit de la Sarthe - Le Mans\n<size=18><i>24 Heures du Mans / 13626 m</i></size>";
                        so.ApplyModifiedProperties();
                    }
                }
            }

            // 7. UI Lap Time Table (3 sectors)
            LapTimeTable[] timeTables = Object.FindObjectsOfType<LapTimeTable>(true);
            foreach (LapTimeTable tt in timeTables)
            {
                SerializedObject so = new SerializedObject(tt);
                SerializedProperty sectorCountProp = so.FindProperty("sectorCount");
                if (sectorCountProp != null)
                {
                    sectorCountProp.intValue = 3;
                    so.ApplyModifiedProperties();
                }
            }

            // 7b. Wire up timing references to vehicle add-ons
            if (timing != null && car != null)
            {
                LapTimer lapTimer = timing.GetComponent<LapTimer>();
                if (lapTimer != null)
                {
                    SerializedObject soTimer = new SerializedObject(lapTimer);
                    var showGUIProp = soTimer.FindProperty("showGUI");
                    if (showGUIProp != null)
                    {
                        showGUIProp.boolValue = false;
                    }
                    var startCountingProp = soTimer.FindProperty("startCounting");
                    if (startCountingProp != null)
                    {
                        startCountingProp.boolValue = false;
                    }
                    var minLapTimeProp = soTimer.FindProperty("minLapTime");
                    if (minLapTimeProp != null)
                    {
                        minLapTimeProp.floatValue = 120.0f;
                    }
                    soTimer.ApplyModifiedProperties();
                    lapTimer.showGUI = false;
                    lapTimer.startCounting = false;
                    lapTimer.minLapTime = 120.0f;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(lapTimer);
                    EditorUtility.SetDirty(lapTimer);
                }
                Transform startLine = timing.transform.Find("StartLine");

                Perrinn424.Battery battery = car.GetComponentInChildren<Perrinn424.Battery>();
                if (battery != null)
                {
                    SerializedObject so = new SerializedObject(battery);
                    so.FindProperty("lapTimer").objectReferenceValue = lapTimer;
                    so.ApplyModifiedProperties();
                }

                RecordedLap pitExitLap = AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_pit_exit.asset");
                RecordedLap trackLap = AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_reference.asset");

                Perrinn424.AutopilotSystem.Autopilot ap = car.GetComponentInChildren<Perrinn424.AutopilotSystem.Autopilot>();
                if (ap != null)
                {
                    SerializedObject so = new SerializedObject(ap);
                    so.FindProperty("timer").objectReferenceValue = lapTimer;
                    so.FindProperty("autoStart").boolValue = false;
                    RecordedLap defaultLap = trackLap != null ? trackLap : pitExitLap;
                    if (defaultLap != null)
                    {
                        so.FindProperty("recordedLap").objectReferenceValue = defaultLap;
                    }
                    so.ApplyModifiedProperties();

                    PathDrawer pd = car.GetComponentInChildren<PathDrawer>();
                    if (pd != null && defaultLap != null)
                    {
                        SerializedObject pdSo = new SerializedObject(pd);
                        pdSo.FindProperty("recordedLap").objectReferenceValue = defaultLap;
                        pdSo.FindProperty("draw").boolValue = true;
                        pdSo.FindProperty("drawAll").boolValue = true;
                        pdSo.FindProperty("color").colorValue = new Color(0.2f, 0.8f, 0.3f, 0.8f);
                        pdSo.ApplyModifiedProperties();
                    }
                }

                Perrinn424.TelemetryLapSystem.TelemetryLapWriter tlw = car.GetComponentInChildren<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>();
                if (tlw != null)
                {
                    SerializedObject so = new SerializedObject(tlw);
                    so.FindProperty("lapTimer").objectReferenceValue = lapTimer;
                    so.ApplyModifiedProperties();
                }

                Perrinn424.SpeedEstimatorSystem.MLSpeedEstimatorContainer ml = car.GetComponentInChildren<Perrinn424.SpeedEstimatorSystem.MLSpeedEstimatorContainer>();
                if (ml != null)
                {
                    SerializedObject so = new SerializedObject(ml);
                    so.FindProperty("lapTimer").objectReferenceValue = lapTimer;
                    so.ApplyModifiedProperties();
                }

                Perrinn424.SpeedEstimatorSystem.KFSpeedEstimator kf = car.GetComponentInChildren<Perrinn424.SpeedEstimatorSystem.KFSpeedEstimator>();
                if (kf != null)
                {
                    SerializedObject so = new SerializedObject(kf);
                    so.FindProperty("lapTimer").objectReferenceValue = lapTimer;
                    so.ApplyModifiedProperties();
                }

                TrackMapUI tm = car.GetComponentInChildren<TrackMapUI>();
                if (tm != null)
                {
                    SerializedObject so = new SerializedObject(tm);
                    SerializedProperty traRefsProp = so.FindProperty("traformTrackReferences");
                    if (traRefsProp != null && traRefsProp.arraySize >= 2)
                    {
                        traRefsProp.GetArrayElementAtIndex(0).FindPropertyRelative("world").objectReferenceValue = car.transform;
                        if (startLine != null)
                        {
                            traRefsProp.GetArrayElementAtIndex(1).FindPropertyRelative("world").objectReferenceValue = startLine;
                        }
                    }
                    so.ApplyModifiedProperties();
                }

                // Configure LeMansPitLimiter
                LeMansPitLimiter pitLimiter = car.GetComponent<LeMansPitLimiter>();
                if (pitLimiter == null) pitLimiter = car.AddComponent<LeMansPitLimiter>();
                pitLimiter.pitSpeedLimitKph = 80.0f;
                pitLimiter.autoPitDetection = true;
                pitLimiter.showHUD = false;

                // Configure LeMansAutopilotManager
                LeMansAutopilotManager apMgr = car.GetComponent<LeMansAutopilotManager>();
                if (apMgr == null) apMgr = car.AddComponent<LeMansAutopilotManager>();
                apMgr.trackLap = AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_reference.asset");
                apMgr.pitExitLap = AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_pit_exit.asset");
                apMgr.pitInLap = AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_pit_in.asset");
                apMgr.continuousLaps = true;
                apMgr.targetLaps = 999;
                apMgr.pitStopDuration = 10.0f;
                apMgr.autoEngageFromPit = false;
                apMgr.showHUD = false;
            }

            // 8. Camera Controller binding
            if (car != null)
            {
                VPCameraController[] cameraControllers = Object.FindObjectsOfType<VPCameraController>(true);
                foreach (VPCameraController cc in cameraControllers)
                {
                    cc.target = car.transform;
                }
            }

            // 9. Position TV Cameras
            SetupTVCameras(car != null ? car.transform : null);

            // 10. Ensure Pit Limiter setup in Input Settings Dialog

            // Rebind inherited HUD and telemetry displays, including VPP's m_lapTimer.
            var trackTimer = timing.GetComponent<LapTimer>();
            foreach (var behaviour in Object.FindObjectsOfType<MonoBehaviour>(true))
            {
                var serialized = new SerializedObject(behaviour);
                var property = serialized.GetIterator();
                while (property.NextVisible(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference && property.type.Contains("LapTimer"))
                        property.objectReferenceValue = trackTimer;
                serialized.ApplyModifiedProperties();
            }

            SpawnCarBeforeFordChicanes();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[LeMans] 424 Le Mans Scene configured successfully with authentic track, environment, pit limiter, and car spawn!");
        }

        public static void SetupLocationScene()
        {
            string scenePath = "Assets/Locations/Le Mans/Le Mans Location Scene.unity";
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            // Clean
            string[] toRemove = new string[] {
                "Nordschleife Graphics",
                "Nordschleife Physics",
                "Nordschleife Timing",
                "Nordschleife Ground Materials",
                "PERRINN 424 Nordschleife",
                "Le Mans TV Cameras",
                "Le Mans Ground Materials",
                "Le Mans Track",
                "Le Mans Environment"
            };

            foreach (string name in toRemove)
            {
                GameObject go = GameObject.Find(name);
                if (go != null)
                {
                    // Unity 2021 cannot remove inherited children from a prefab instance.
                    // Only unpack the containing scene rig when a track object is nested.
                    if (PrefabUtility.IsPartOfPrefabInstance(go))
                        PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(go),
                            PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    Debug.Log("[LeMans] Removing previous circuit object: " + name);
                    Object.DestroyImmediate(go);
                }
            }

            // Build track and environment
            BuildModularTrack();
            BuildEnvironment();
            EnsureGroundMaterials();

            // Timing
            GameObject timing = GameObject.Find("Le Mans Timing");
            if (timing != null) Object.DestroyImmediate(timing);

            GameObject timingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Locations/Le Mans/Prefabs/Le Mans Timing.prefab");
            if (timingPrefab != null)
            {
                timing = (GameObject)PrefabUtility.InstantiatePrefab(timingPrefab);
                timing.name = "Le Mans Timing";
                timing.transform.position = Vector3.zero;
                timing.transform.rotation = Quaternion.identity;
            }

            // Overview Camera looking at the main straight
            Camera cam = Object.FindObjectOfType<Camera>();
            if (cam != null)
            {
                cam.transform.position = new Vector3(-170.0f, 18.0f, 1000.0f);
                cam.transform.rotation = Quaternion.Euler(15.0f, -4.56f, 0.0f);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[LeMans] Le Mans Location Scene configured successfully!");
        }

        public static GameObject BuildModularTrack()
        {
            GameObject trackRoot = new GameObject("Le Mans Track");
            trackRoot.transform.position = Vector3.zero;
            trackRoot.transform.rotation = Quaternion.identity;

            string meshDir = "Assets/Locations/Le Mans/Meshes";

            // Reuse the official Unity 2021 surface physics materials.
            PhysicMaterial asphaltPhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Asphalt.physicMaterial");
            PhysicMaterial concretePhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Concrete.physicMaterial");
            PhysicMaterial gravelPhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Gravel Trap.physicMaterial");
            PhysicMaterial grassPhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Grass.physicMaterial");
            PhysicMaterial barrierPhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Metal Barrier.physicMaterial");

            // 1. Main Asphalt & Pit Lane (ASPH, PITS) -> Asphalt physics
            AddCollisionCategory("Road", $"{meshDir}/LeMans_Road.obj", trackRoot.transform, asphaltPhys);

            // 2. Kerbs (CURB) -> Concrete physics
            AddCollisionCategory("Kerbs", $"{meshDir}/LeMans_Kerbs.obj", trackRoot.transform, concretePhys);

            // 3. Painted Asphalt & Outer Paved Runoffs (GREEN, OUT, OUTSUB) -> ASPHALT physics!
            // Crucial: Green/blue painted tarmac & asphalt aprons have proper asphalt grip, NOT grass or gravel drag!
            AddCollisionCategory("Runoff Asphalt (Green & Blue Tarmac)", $"{meshDir}/LeMans_Runoff_Asphalt.obj", trackRoot.transform, asphaltPhys);

            // 4. Sand & Gravel Traps (SAND) -> Authentic high rolling resistance gravel trap physics!
            AddCollisionCategory("Gravel & Sand Traps", $"{meshDir}/LeMans_Gravel.obj", trackRoot.transform, gravelPhys);

            // 5. Grass (GRASS) -> Real grass slip & friction
            AddCollisionCategory("Grass", $"{meshDir}/LeMans_Grass.obj", trackRoot.transform, grassPhys);

            // 6. Barriers & Walls (WALL) -> Metal barrier / wall physics
            AddCollisionCategory("Walls", $"{meshDir}/LeMans_Walls.obj", trackRoot.transform, barrierPhys);

            // 7. Safety Catch Floor (Anti-Void Barrier Shield)
            GameObject safetyFloor = new GameObject("Safety Catch Floor");
            safetyFloor.transform.SetParent(trackRoot.transform, false);
            safetyFloor.transform.position = new Vector3(1700f, -6f, -600f);
            BoxCollider safetyBox = safetyFloor.AddComponent<BoxCollider>();
            safetyBox.size = new Vector3(7000f, 2f, 8000f);
            safetyBox.sharedMaterial = grassPhys;

            return trackRoot;
        }

        public static GameObject BuildEnvironment()
        {
            GameObject envRoot = new GameObject("Le Mans Environment");
            envRoot.transform.position = Vector3.zero;
            envRoot.transform.rotation = Quaternion.identity;

            string envDir = "Assets/Locations/Le Mans/Environment";
            PhysicMaterial asphaltPhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Asphalt.physicMaterial");
            PhysicMaterial concretePhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Concrete.physicMaterial");
            PhysicMaterial gravelPhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Gravel Trap.physicMaterial");
            PhysicMaterial grassPhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Grass.physicMaterial");
            PhysicMaterial barrierPhys = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/Metal Barrier.physicMaterial");

            // 1. Visual Track Surface (Visual rendering only; physical collision is handled cleanly by Le Mans Track)
            AddVisualCategory("Visual Track Surface", $"{envDir}/LeMans_Visual_Track.obj", envRoot.transform, null);

            // 2. Structures & Dunlop Bridge (Dunlop bridge, grandstands, towers, podium, paddock)
            AddVisualCategory("Structures & Dunlop Bridge", $"{envDir}/LeMans_Visual_Structures.obj", envRoot.transform, null);

            // 3. Barriers & Catch Fences (Armco guardrails, concrete walls, catch fences)
            AddVisualCategory("Barriers & Catch Fences", $"{envDir}/LeMans_Visual_Barriers.obj", envRoot.transform, null);

            // 4. Props, Lights & Gantries (Track lights, electronic digiflags, trackside signs)
            AddVisualCategory("Props, Lights & Gantries", $"{envDir}/LeMans_Visual_Props.obj", envRoot.transform, null);

            // 5. Buildings & Garages (Paddock buildings, pit boxes)
            AddVisualCategory("Buildings & Garages", $"{envDir}/buildings.obj", envRoot.transform, null);

            // 6. Trackside Equipment (Pit equipment, lamps, gantries)
            AddVisualCategory("Trackside Equipment", $"{envDir}/others.obj", envRoot.transform, null);

            // 7. Tire Walls (All tire barriers around circuit)
            AddVisualCategory("Tire Walls", $"{envDir}/tyres.obj", envRoot.transform, null);

            // 8. Glass & Windows (Transparent building windows)
            AddVisualCategory("Glass & Windows", $"{envDir}/glass.obj", envRoot.transform, null);

            // 9. Foliage & Vegetation (Double-Sided 3D Trees, forests, bushes along track)
            AddVisualCategory("Vegetation Part 1", $"{envDir}/vegetation.obj", envRoot.transform, null);
            AddVisualCategory("Vegetation Part 2", $"{envDir}/vegetation_2.obj", envRoot.transform, null);

            // 10. Dynamic Pit Limiter Boards with full PhysX collision ("bisa kesepak")
            AddPitLimiterBoards(envRoot.transform);

            LeMansGraphicsOptimisation.Apply(envRoot);
            var trackLimitPrefabs = new[] {
                "Dunlop Curve Track Limit Markers",
                "Dunlop Chicane Track Limit Markers",
                "Tertre Rouge Track Limit Markers",
                "Forza Chicane Entry Track Limit Marker",
                "Forza Chicane Exit Track Limit Markers",
                "Michelin Chicane Entry Track Limit Marker",
                "Michelin Chicane Exit Track Limit Markers",
                "Late Lap Left Apex Track Limit Markers",
                "Late Lap Right Runoff Track Limit Markers",
                "First Ford Chicane Apex Track Limit Markers",
                "Final Ford Chicane Apex Track Limit Markers"
            };
            foreach (var prefabName in trackLimitPrefabs)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    $"Assets/Locations/Le Mans/Prefabs/{prefabName}.prefab");
                if (prefab != null)
                    PrefabUtility.InstantiatePrefab(prefab, envRoot.transform);
            }
            return envRoot;
        }

        private static void AddVisualTrackWithColliders(string categoryName, string modelPath, Transform parent,
            PhysicMaterial asphaltPhys, PhysicMaterial concretePhys, PhysicMaterial gravelPhys, PhysicMaterial grassPhys)
        {
            GameObject modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (modelPrefab == null)
            {
                Debug.LogWarning($"[LeMans] Visual model not found: {modelPath}");
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab);
            instance.name = categoryName;
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            var asphaltMats = new System.Collections.Generic.HashSet<string>() {
                "asph_mid", "asph_strip", "asph_new", "asphalt_b", "pits", "out", "out2", "greenconc", "porsche_stripes"
            };
            var kerbMats = new System.Collections.Generic.HashSet<string>() {
                "Curbs", "curbs_2", "curbs_3", "concrete_stipes"
            };
            var gravelMats = new System.Collections.Generic.HashSet<string>() {
                "sand", "sandbrd"
            };
            var grassMats = new System.Collections.Generic.HashSet<string>() {
                "grass_int", "grass_ext", "grassbrd", "porsche_grass", "ivy"
            };

            MeshFilter[] meshFilters = instance.GetComponentsInChildren<MeshFilter>(true);
            int colliderCount = 0;
            foreach (MeshFilter mf in meshFilters)
            {
                if (mf.sharedMesh == null) continue;

                mf.gameObject.isStatic = true;
                GameObjectUtility.SetStaticEditorFlags(mf.gameObject, StaticEditorFlags.ContributeGI | StaticEditorFlags.OccludeeStatic);

                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mr.sharedMaterial == null) continue;

                string matName = mr.sharedMaterial.name;
                PhysicMaterial targetPhys = null;

                if (asphaltMats.Contains(matName)) targetPhys = asphaltPhys;
                else if (kerbMats.Contains(matName)) targetPhys = concretePhys;
                else if (gravelMats.Contains(matName)) targetPhys = gravelPhys;
                else if (grassMats.Contains(matName)) targetPhys = grassPhys;

                if (targetPhys != null)
                {
                    MeshCollider mc = mf.gameObject.GetComponent<MeshCollider>();
                    if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    mc.convex = false;
                    mc.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation;
                    mc.sharedMaterial = targetPhys;
                    colliderCount++;
                }
            }

            Debug.Log($"[LeMans] Added {categoryName} ({meshFilters.Length} visual meshes, {colliderCount} physical colliders - zero holes).");
        }

        private static void AddVisualCategory(string categoryName, string modelPath, Transform parent, PhysicMaterial physMat)
        {
            GameObject modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (modelPrefab == null)
            {
                Debug.LogWarning($"[LeMans] Visual model not found: {modelPath}");
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab);
            instance.name = categoryName;
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            MeshFilter[] meshFilters = instance.GetComponentsInChildren<MeshFilter>(true);
            foreach (MeshFilter mf in meshFilters)
            {
                if (mf.sharedMesh == null) continue;

                string n = mf.gameObject.name;
                bool isTrackLimitMarker = n.StartsWith("AC_POBJECT_CONE") || n.StartsWith("AC_POBJECT_MARKER") || n.StartsWith("AC_POBJECT_GREEN") || n.StartsWith("AC_POBJECT_PITENTRY");

                if (isTrackLimitMarker)
                {
                    // Track limit marker must NOT be static so it can trigger and vanish cleanly
                    mf.gameObject.isStatic = false;

                    // Non-blocking trigger with dynamic flying prop ("kepental", never halts car)
                    var box = mf.gameObject.GetComponent<BoxCollider>();
                    if (box == null) box = mf.gameObject.AddComponent<BoxCollider>();
                    box.center = mf.sharedMesh.bounds.center;
                    box.size = mf.sharedMesh.bounds.size;
                    box.isTrigger = true;

                    var marker = mf.gameObject.GetComponent<Perrinn424.LeMans.LeMansTrackLimitMarker>();
                    if (marker == null) marker = mf.gameObject.AddComponent<Perrinn424.LeMans.LeMansTrackLimitMarker>();
                    marker.propMass = 3.0f;
                }
                else
                {
                    mf.gameObject.isStatic = true;
                    GameObjectUtility.SetStaticEditorFlags(mf.gameObject, StaticEditorFlags.ContributeGI | StaticEditorFlags.OccludeeStatic);

                    if (physMat != null)
                    {
                        // Add collider if physics material is provided (e.g. for barriers, buildings, tyre walls)
                        MeshCollider mc = mf.gameObject.GetComponent<MeshCollider>();
                        if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();
                        mc.sharedMesh = mf.sharedMesh;
                        mc.convex = false;
                        mc.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation;
                        mc.sharedMaterial = physMat;
                    }
                }
            }

            Debug.Log($"[LeMans] Added {categoryName} ({meshFilters.Length} visual meshes).");
        }

        private static void AddCollisionCategory(string categoryName, string modelPath, Transform parent, PhysicMaterial physMat)
        {
            GameObject modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (modelPrefab == null)
            {
                Debug.LogWarning($"[LeMans] Collision model not found: {modelPath}");
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab);
            instance.name = categoryName;
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            Material pitsMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Locations/Le Mans/Environment/Materials/pits.mat");
            Material greenMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Locations/Le Mans/Environment/Materials/greenconc.mat");
            Material asphMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Locations/Le Mans/Environment/Materials/asph_mid.mat");
            Material curbsMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Locations/Le Mans/Environment/Materials/Curbs.mat");
            Material outMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Locations/Le Mans/Environment/Materials/out.mat");
            Material grassMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Locations/Le Mans/Environment/Materials/grass_ext.mat");
            Material sandMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Locations/Le Mans/Environment/Materials/sand.mat");
            Material barrierMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Locations/Le Mans/Materials/LeMans_Barrier.mat");

            MeshFilter[] meshFilters = instance.GetComponentsInChildren<MeshFilter>(true);
            foreach (MeshFilter mf in meshFilters)
            {
                if (mf.sharedMesh == null) continue;

                mf.gameObject.isStatic = true;
                GameObjectUtility.SetStaticEditorFlags(mf.gameObject, StaticEditorFlags.ContributeGI | StaticEditorFlags.OccludeeStatic);

                MeshCollider mc = mf.gameObject.GetComponent<MeshCollider>();
                if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();

                mc.sharedMesh = mf.sharedMesh;
                mc.convex = false;
                mc.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.EnableMeshCleaning | MeshColliderCookingOptions.WeldColocatedVertices | MeshColliderCookingOptions.UseFastMidphase;
                if (physMat != null) mc.sharedMaterial = physMat;

                // Physical collision meshes must be invisible PhysX colliders so they do not occlude or z-fight with authentic Assetto Corsa visual models
                MeshRenderer mr = mf.gameObject.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.enabled = false;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
            }

            Debug.Log($"[LeMans] Added physical {categoryName} ({meshFilters.Length} visual colliders).");
        }

        private static void AddPitLimiterBoards(Transform parent)
        {
            string boardPath = "Assets/Locations/Le Mans/Environment/PitLimiter_Board.obj";
            GameObject boardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(boardPath);
            if (boardPrefab == null)
            {
                Debug.LogWarning($"[LeMans] PitLimiter_Board model not found at {boardPath}");
                return;
            }

            GameObject boardsRoot = new GameObject("Pit Limiter Boards");
            boardsRoot.transform.SetParent(parent, false);

            // Three authentic board locations:
            // 1. Pit Entry Right (-152.82, 4.98, 925.93)
            // 2. Pit Entry Left  (-146.28, 4.96, 927.02)
            // 3. Pit Exit Traffic Light (-137.40, 11.80, 1453.00) right under the green/red pit exit light!
            var boardConfigs = new (string name, Vector3 pos, Quaternion rot)[]
            {
                ("Pit Limiter Board (Entry Right)", new Vector3(-152.82f, 4.98f, 925.93f), Quaternion.Euler(0f, 180f, 0f)),
                ("Pit Limiter Board (Entry Left)",  new Vector3(-146.28f, 4.96f, 927.02f), Quaternion.Euler(0f, 180f, 0f)),
                ("Pit Limiter Board (Exit Light)",  new Vector3(-137.40f, 11.80f, 1453.00f), Quaternion.Euler(0f, 0f, 0f))
            };

            foreach (var cfg in boardConfigs)
            {
                GameObject boardGo = (GameObject)PrefabUtility.InstantiatePrefab(boardPrefab);
                boardGo.name = cfg.name;
                boardGo.transform.SetParent(boardsRoot.transform, false);
                boardGo.transform.position = cfg.pos;
                boardGo.transform.rotation = cfg.rot;
                boardGo.isStatic = false; // Must be dynamic for physics!

                // Configure dynamic Rigidbody
                Rigidbody rb = boardGo.GetComponent<Rigidbody>();
                if (rb == null) rb = boardGo.AddComponent<Rigidbody>();
                rb.mass = 12.0f;
                rb.drag = 0.4f;
                rb.angularDrag = 0.8f;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.interpolation = RigidbodyInterpolation.Interpolate;

                // Configure BoxCollider
                BoxCollider col = boardGo.GetComponent<BoxCollider>();
                if (col == null) col = boardGo.AddComponent<BoxCollider>();
                col.size = new Vector3(0.42f, 0.55f, 0.35f);
                col.center = new Vector3(0.0f, 0.275f, 0.0f);

                // Attach reactive impact behavior
                PitLimiterBoard reactive = boardGo.GetComponent<PitLimiterBoard>();
                if (reactive == null) reactive = boardGo.AddComponent<PitLimiterBoard>();
                reactive.boardMass = 12.0f;
                reactive.collisionImpulseFactor = 1.4f;
                reactive.upwardKickForce = 4.0f;

                Debug.Log($"[LeMans] Configured dynamic physical pit limiter board: {cfg.name} at {cfg.pos}");
            }
        }

        private static void EnsureGroundMaterials()
        {
            VPGroundMaterialManager gmm = Object.FindObjectOfType<VPGroundMaterialManager>();
            if (gmm == null)
            {
                GameObject gmmPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Locations/Le Mans/Prefabs/Le Mans Ground Materials.prefab");
                if (gmmPrefab != null)
                {
                    GameObject gmmGo = (GameObject)PrefabUtility.InstantiatePrefab(gmmPrefab);
                    gmmGo.name = "Le Mans Ground Materials";
                }
            }
        }

        private static void SetupTVCameras(Transform carTarget)
        {
            GameObject tvCamRoot = GameObject.Find("Le Mans TV Cameras");
            string prefabPath = "Assets/Locations/Le Mans/Prefabs/Le Mans TV Cameras.prefab";

            GameObject ccChild = GameObject.Find("Controllers/Camera Controller/Camera Controller");
            if (ccChild == null) ccChild = GameObject.Find("Camera Controller");

            // Trackside cameras use authored world coordinates. The inner controller is
            // moved by VPP/Cinemachine and must never be an ancestor of those cameras.
            Transform tracksideParent = ccChild != null ? ccChild.transform.parent : null;

            if (tvCamRoot != null && tvCamRoot.transform.childCount != 38)
            {
                Object.DestroyImmediate(tvCamRoot);
                tvCamRoot = null;
            }

            if (tvCamRoot == null)
            {
                GameObject tvPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (tvPrefab != null)
                {
                    tvCamRoot = (GameObject)PrefabUtility.InstantiatePrefab(tvPrefab, tracksideParent);
                    tvCamRoot.name = "Le Mans TV Cameras";
                }
                else
                {
                    tvCamRoot = new GameObject("Le Mans TV Cameras");
                    tvCamRoot.transform.SetParent(tracksideParent, false);
                }
            }

            // Save camera targets and settings as Unity 2021 scene objects.
            if (PrefabUtility.IsPartOfPrefabInstance(tvCamRoot))
                PrefabUtility.UnpackPrefabInstance(tvCamRoot, PrefabUnpackMode.Completely,
                    InteractionMode.AutomatedAction);

            tvCamRoot.transform.SetParent(tracksideParent, false);
            tvCamRoot.transform.localPosition = Vector3.zero;
            tvCamRoot.transform.localRotation = Quaternion.identity;
            tvCamRoot.transform.localScale = Vector3.one;

            Transform com = null;
            if (carTarget != null)
            {
                com = carTarget.Find("CoM");
                if (com == null) com = carTarget;
            }

            // Ensure CinemachineClearShot root coordinator
            var cs = tvCamRoot.GetComponent<Cinemachine.CinemachineClearShot>();
            if (cs == null) cs = tvCamRoot.AddComponent<Cinemachine.CinemachineClearShot>();
            if (com != null) cs.LookAt = com;
            cs.Priority = 20;
            cs.m_MinDuration = 0.2f;
            cs.m_DefaultBlend = new Cinemachine.CinemachineBlendDefinition(Cinemachine.CinemachineBlendDefinition.Style.Cut, 0f);

            // Ensure LeMansBroadcastDirector on root coordinator (authentically directs 38 sectors from cameras.ini)
            var oldClosest = tvCamRoot.GetComponent<ClosestCameraEvaluator>();
            if (oldClosest != null) Object.DestroyImmediate(oldClosest);


            var director = tvCamRoot.GetComponent<Perrinn424.CameraSystem.LeMansBroadcastDirector>();
            if (director == null) director = tvCamRoot.AddComponent<Perrinn424.CameraSystem.LeMansBroadcastDirector>();

            RecordedLap trackLap = AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_reference.asset");
            if (trackLap != null) director.trackCenterline = trackLap;

            #pragma warning disable CS0618
            // Ensure CinemachineCollider with avoidObstacles = false (broadcast cameras must not be pulled forward onto the car)
            var col = tvCamRoot.GetComponent<Cinemachine.CinemachineCollider>();
            if (col == null) col = tvCamRoot.AddComponent<Cinemachine.CinemachineCollider>();
            col.m_AvoidObstacles = false;
            col.m_MinimumDistanceFromTarget = 0.1f;
            col.m_CameraRadius = 0.1f;

            // Ensure all 38 child virtual cameras have LookAt set to CoM, Priority 0, and proper fixed/dynamic naming
            int[] fixedIndices = new int[] { 6, 16, 25 };
            float[] fixedFovs = new float[] { 43f, 46f, 41f };

            var authoredCameras = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath)
                .GetComponentsInChildren<Cinemachine.CinemachineVirtualCamera>(true);
            var vcams = tvCamRoot.GetComponentsInChildren<Cinemachine.CinemachineVirtualCamera>(true);
            for (int i = 0; i < vcams.Length; i++)
            {
                var vcam = vcams[i];
                if (com != null) vcam.LookAt = com;
                vcam.Priority = 0;
                vcam.m_Lens.NearClipPlane = 0.1f;
                vcam.m_Lens.FarClipPlane = 3000f;

                // Child iteration order is unrelated to the sector number. Recover the
                // authored identity by its fixed position, including older misnamed scenes.
                var authored = System.Array.Find(authoredCameras, camera =>
                    Vector3.Distance(camera.transform.localPosition, vcam.transform.localPosition) < .001f);
                if (authored == null) throw new System.InvalidOperationException("Unknown Le Mans TV camera position.");
                vcam.gameObject.name = authored.name;
                vcam.m_Lens.FieldOfView = authored.m_Lens.FieldOfView;
                var number = System.Text.RegularExpressions.Regex.Match(authored.name, @"Camera (\d+)");
                int cameraIndex = int.Parse(number.Groups[1].Value);
                int fixedMatch = System.Array.IndexOf(fixedIndices, cameraIndex);
                if (fixedMatch >= 0)
                {
                    vcam.gameObject.name = $"TV Camera {cameraIndex} -";
                    vcam.m_Lens.FieldOfView = fixedFovs[fixedMatch];
                }

                // Ensure each broadcast camera has LeMansBroadcastDirector to evaluate its own sector ShotQuality
                var cClosest = vcam.GetComponent<ClosestCameraEvaluator>();
                if (cClosest != null) Object.DestroyImmediate(cClosest);


                var cDir = vcam.GetComponent<Perrinn424.CameraSystem.LeMansBroadcastDirector>();
                if (cDir == null) cDir = vcam.gameObject.AddComponent<Perrinn424.CameraSystem.LeMansBroadcastDirector>();
                if (trackLap != null) cDir.trackCenterline = trackLap;
            }
#pragma warning restore CS0618

            // Wire up CameraController and TVCameraZoomController
            var cc = Object.FindObjectOfType<Perrinn424.CameraSystem.CameraController>();
            var zoom = Object.FindObjectOfType<Perrinn424.TVCameraZoomController>();
            Camera mainCam = Camera.main;

            if (cc != null && ccChild != null)
            {
                cc.tvCameraSystem = ccChild.transform;
                if (mainCam != null) cc.mainCamera = mainCam;
                EditorUtility.SetDirty(cc);
            }

            if (zoom != null && ccChild != null)
            {
                zoom.tvCameraSystem = ccChild.transform;
                if (mainCam != null) zoom.mainCamera = mainCam;
                EditorUtility.SetDirty(zoom);
            }

            EditorUtility.SetDirty(tvCamRoot);
            Debug.Log($"[LeMans] TV Cameras configured successfully ({vcams.Length} broadcast cameras with CinemachineClearShot and ClosestCameraEvaluator).");
        }

        public static void RemoveNordschleifeSegments(GameObject car)
        {
            foreach (var aero in car.GetComponentsInChildren<Perrinn424Aerodynamics>(true))
                ClearSegmentArray(aero, "noDRSSegment");
            foreach (var regen in car.GetComponentsInChildren<Perrinn424RegenPower>(true))
                ClearSegmentArray(regen, "regenPowerSegments");
            foreach (var limiter in car.GetComponentsInChildren<Perrinn424SpeedLimiter>(true))
                ClearSegmentArray(limiter, "speedLimiterSegments");
        }

        private static void ClearSegmentArray(Component component, string propertyName)
        {
            var serialized = new SerializedObject(component);
            var segments = serialized.FindProperty(propertyName);
            if (segments.arraySize == 0) return;
            Undo.RecordObject(component, "Remove Nordschleife Segments");
            segments.ClearArray();
            serialized.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorUtility.SetDirty(component);
            EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
        }

        [MenuItem("PERRINN 424/Circuits/Le Mans/Spawn car/Before Ford chicanes", priority = 140)]
        public static void SpawnCarBeforeFordChicanes()
        {
            var car = GameObject.Find("PERRINN 424 Le Mans");
            var lap = AssetDatabase.LoadAssetAtPath<RecordedLap>(
                "Assets/Locations/Le Mans/Data/Le Mans_reference.asset");
            if (car == null || lap == null || lap.samples == null || lap.samples.Count < 2)
                throw new InvalidOperationException("The Le Mans car and recorded racing trajectory are required.");

            // The recording ends at the timing line. About 500 m before it is
            // the straight approach to both Ford chicanes, before braking/turn-in.
            float remaining = 500f;
            Sample spawn = lap.samples[0];
            for (int i = lap.samples.Count - 1; i > 0; i--)
            {
                var previous = lap.samples[i - 1];
                var current = lap.samples[i];
                float length = Vector3.Distance(previous.position, current.position);
                if (length > 0f && remaining <= length)
                {
                    spawn = Sample.Lerp(current, previous, remaining / length);
                    break;
                }
                remaining -= length;
            }

            // The AI trajectory's height is above the asphalt. Use the physical
            // road for the spawn height, with 5 cm of chassis-origin clearance.
            Physics.SyncTransforms();
            var groundHits = Physics.RaycastAll(spawn.position + Vector3.up * 2f,
                Vector3.down, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Where(hit => !hit.collider.transform.IsChildOf(car.transform) &&
                    hit.collider.gameObject.scene == car.scene)
                .OrderBy(hit => hit.distance).ToArray();
            if (groundHits.Length == 0)
                throw new InvalidOperationException("No physical road found below the Le Mans start position.");
            spawn.position.y = groundHits[0].point.y + 0.05f;

            Undo.RecordObject(car.transform, "Spawn Car Before Ford Chicanes");
            car.transform.SetPositionAndRotation(spawn.position, spawn.rotation);
            PrefabUtility.RecordPrefabInstancePropertyModifications(car.transform);
            var rb = car.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.position = spawn.position;
                rb.rotation = spawn.rotation;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            var limiter = car.GetComponent<LeMansPitLimiter>();
            if (limiter != null)
            {
                Undo.RecordObject(limiter, "Set On-track Start");
                limiter.ClearOverride();
                limiter.pitLimiterActive = false;
                EditorUtility.SetDirty(limiter);
            }

            var autopilot = car.GetComponentInChildren<Autopilot>();
            if (autopilot != null)
            {
                Undo.RecordObject(autopilot, "Set On-track Trajectory");
                var drawer = car.GetComponentInChildren<PathDrawer>();
                if (drawer != null) Undo.RecordObject(drawer, "Set On-track Trajectory");
                if (autopilot.IsOn) autopilot.ToggleStatus();
                autopilot.SelectReference(lap);
                PrefabUtility.RecordPrefabInstancePropertyModifications(autopilot);
                EditorUtility.SetDirty(autopilot);
                if (drawer != null)
                {
                    PrefabUtility.RecordPrefabInstancePropertyModifications(drawer);
                    EditorUtility.SetDirty(drawer);
                }
            }

            EditorUtility.SetDirty(car);
            EditorSceneManager.MarkSceneDirty(car.scene);
            Debug.Log("[LeMans] Car placed on the racing trajectory before both Ford chicanes, stationary and facing forwards.");
        }

        [MenuItem("PERRINN 424/Circuits/Le Mans/Spawn car/Start grid", priority = 141)]
        public static void SpawnCarOnStartGrid()
        {
            GameObject car = GameObject.Find("PERRINN 424 Le Mans");
            if (car == null) car = GameObject.Find("PERRINN 424 Nordschleife");
            if (car != null)
            {
                Vector3 pos = new Vector3(-185.59f, 6.78f, 1061.06f);
                Quaternion rot = Quaternion.Euler(0.0f, 4.8f, 0.0f);
                Undo.RecordObject(car.transform, "Spawn Car on Start Grid");
                car.transform.position = pos;
                car.transform.rotation = rot;
                Rigidbody rb = car.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.position = pos;
                    rb.rotation = rot;
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.WakeUp();
                }

                // Initialize autopilot and pit limiter for manual driving on track
                LeMansAutopilotManager apMgr = car.GetComponent<LeMansAutopilotManager>();
                if (apMgr != null)
                {
                    apMgr.TransitionToState(LeMansAutopilotManager.AutopilotState.Idle);
                }

                LeMansPitLimiter limiter = car.GetComponent<LeMansPitLimiter>();
                if (limiter != null)
                {
                    limiter.ClearOverride();
                    limiter.pitLimiterActive = false;
                }

                Perrinn424.AutopilotSystem.Autopilot ap = car.GetComponentInChildren<Perrinn424.AutopilotSystem.Autopilot>();
                RecordedLap trackLap = AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_reference.asset");
                if (ap != null && trackLap != null)
                {
                    ap.SelectReference(trackLap);
                    if (ap.IsOn) ap.ToggleStatus();
                }

                EditorUtility.SetDirty(car);
                Debug.Log("[LeMans] Car placed on Start/Finish Grid facing down the track!");
            }
        }

        [MenuItem("PERRINN 424/Circuits/Le Mans/Spawn car/Pit box", priority = 142)]
        public static void SpawnCarInPitBox()
        {
            GameObject car = GameObject.Find("PERRINN 424 Le Mans");
            if (car == null) car = GameObject.Find("PERRINN 424 Nordschleife");
            if (car != null)
            {
                Vector3 pos = new Vector3(-135.00f, 9.840f, 1360.00f);
                Quaternion rot = Quaternion.Euler(-0.50f, 4.0f, 0.0f);
                Undo.RecordObject(car.transform, "Spawn Car in Pit Box");
                car.transform.position = pos;
                car.transform.rotation = rot;
                Rigidbody rb = car.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.position = pos;
                    rb.rotation = rot;
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.WakeUp();
                }

                // Initialize autopilot and pit limiter for manual pit exit
                LeMansAutopilotManager apMgr = car.GetComponent<LeMansAutopilotManager>();
                if (apMgr != null)
                {
                    apMgr.TransitionToState(LeMansAutopilotManager.AutopilotState.Idle);
                }

                LeMansPitLimiter limiter = car.GetComponent<LeMansPitLimiter>();
                if (limiter != null)
                {
                    limiter.ClearOverride();
                    limiter.pitLimiterActive = true;
                }

                Perrinn424.AutopilotSystem.Autopilot ap = car.GetComponentInChildren<Perrinn424.AutopilotSystem.Autopilot>();
                RecordedLap exitLap = AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_pit_exit.asset");
                if (ap != null && exitLap != null)
                {
                    ap.SelectReference(exitLap);
                    if (ap.IsOn) ap.ToggleStatus();
                }

                EditorUtility.SetDirty(car);
                Debug.Log("[LeMans] Car placed in Pit Box 0 with 80 km/h Pit Limiter ready for Pit Exit!");
            }
        }

    }
}
