using System;
using System.Linq;
using Perrinn424.AutopilotSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;

namespace Perrinn424
{
    public static class SetupGoodwoodScene
    {
        public const string ScenePath = "Assets/Scenes/424 Goodwood Scene.unity";
        const string Geometry = "Assets/Locations/Goodwood/Geometry/";
        const string Surfaces = "Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/";

        public static void Build()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            Perrinn424.EditorTools.CircuitAltitudeTools.Apply(car.GetComponentInChildren<Perrinn424Aerodynamics>(true), "goodwood");
            var timer = Object.FindObjectOfType<LapTimer>();
            var transponder = car.GetComponent<Transponder>();
            var oldTrack = GameObject.Find("Le Mans Track");
            var oldEnvironment = GameObject.Find("Le Mans Environment");
            Object.DestroyImmediate(oldTrack);
            Object.DestroyImmediate(oldEnvironment);
            car.name = "PERRINN 424 Goodwood";
            RemoveCarComponent(car, "LeMansAutopilotManager");
            RemoveCarComponent(car, "LeMansPitLimiter");
            var autopilot = car.GetComponentInChildren<Autopilot>(true);
            autopilot.gameObject.SetActive(true);
            var lap = AssetDatabase.LoadAssetAtPath<RecordedLap>(
                "Assets/Locations/Goodwood/Goodwood 32.416 Autopilot.asset");
            if (!lap) throw new InvalidOperationException("Missing the Goodwood Autopilot recording.");
            autopilot.SelectReference(lap);
            var authoredAutopilot = new SerializedObject(autopilot);
            authoredAutopilot.FindProperty("autoStart").boolValue = false;
            authoredAutopilot.FindProperty("pointToPoint").boolValue = true;
            authoredAutopilot.ApplyModifiedPropertiesWithoutUndo();
            var controls = autopilot.GetComponent<AutopilotInputController>();
            controls.enabled = true;
            PrefabUtility.RecordPrefabInstancePropertyModifications(autopilot.GetComponent<PathDrawer>());
            PrefabUtility.RecordPrefabInstancePropertyModifications(autopilot);
            PrefabUtility.RecordPrefabInstancePropertyModifications(controls);

            var writer = car.transform.Find("TelemetryLapWriter");
            writer.gameObject.SetActive(true);
            var groundManager = GameObject.Find("Le Mans Ground Materials");
            PrefabUtility.UnpackPrefabInstance(groundManager, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            groundManager.name = "Goodwood Ground Materials";
            foreach (var camera in Object.FindObjectsOfType<Cinemachine.CinemachineVirtualCamera>(true))
                if (camera.gameObject.scene == scene && camera.name.StartsWith("TV Camera ", StringComparison.Ordinal))
                    camera.gameObject.SetActive(false);

            PrefabUtility.UnpackPrefabInstance(timer.gameObject, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            for (int i = timer.transform.childCount - 1; i >= 0; --i)
                Object.DestroyImmediate(timer.transform.GetChild(i).gameObject);
            timer.name = "Goodwood Timing";
            timer.startCounting = false;
            timer.minLapTime = 10f;
            timer.sectors = 3;

            var track = new GameObject("Goodwood Festival of Speed");
            var asphalt = Surface("Asphalt");
            var grass = Surface("Grass");
            var barrier = Surface("Metal Barrier");
            var road = AddMesh(track.transform, "GunnarRoad", false, asphalt);
            var trackLimits = new SerializedObject(car.GetComponent<Perrinn424CollisionPenalty>());
            trackLimits.FindProperty("trackLimitsSurface").objectReferenceValue = road.transform;
            trackLimits.FindProperty("trackLimitsColliderPrefix").stringValue = "";
            trackLimits.ApplyModifiedPropertiesWithoutUndo();
            AddMesh(track.transform, "GunnarRoadVisual", true, null);
            AddMesh(track.transform, "GunnarFlint", true, barrier);
            AddMesh(track.transform, "GunnarHay", true, barrier);
            AddMesh(track.transform, "GunnarHouse", true, barrier);
            foreach (string name in new[] { "GunnarTerrain", "GunnarTerrainUpper", "GunnarUnderlay",
                         "GunnarGround01", "GunnarGround02", "GunnarNearGround01", "GunnarNearGround02",
                         "Gunnargras_uebergang" })
                AddMesh(track.transform, name, true, name == "Gunnargras_uebergang" ? null : grass);
            AddMesh(track.transform, "GunnarTrees", true, null);
            AddMesh(track.transform, "GunnarBanners", true, null);
            transponder.trackMaterials = new[] { asphalt };
            PrefabUtility.RecordPrefabInstancePropertyModifications(transponder);

            var run = timer.gameObject.AddComponent<GoodwoodRun>();
            run.car = car;
            run.timer = timer;
            run.gates = new Transform[4];
            run.gateWidths = new float[4];
            Gate(run, 0, "Standing start", new Vector3(159.59182f, .52124f, 204.43195f), new Vector3(161.03460f, .52124f, 214.20393f));
            Gate(run, 1, "Sector 1", new Vector3(29.90233f, 10.34677f, 513.49637f), new Vector3(36.17555f, 10.14367f, 505.97522f));
            Gate(run, 2, "Sector 2", new Vector3(266.25018f, 25.35364f, 887.14646f), new Vector3(273.83057f, 24.82746f, 890.09207f));
            Gate(run, 3, "Finish", new Vector3(48.71238f, 94.67339f, 1709.52788f), new Vector3(57.65662f, 94.67349f, 1713.20560f));

            GoodwoodRoadMarkings.AddStartLine(run, track.transform.Find("GunnarRoadVisual").GetComponent<MeshFilter>());

            GoodwoodStartTrees.Add(track.transform, run.gates[0]);

            GoodwoodStartSpectators.Add(track.transform, run.gates[0]);
            GoodwoodGrandstands.Add(track.transform, lap);
            GoodwoodWoodland.Add(track.transform, lap);
            GoodwoodBaleBoards.Add(track.transform, lap);

            var mainBridge = GoodwoodMainBridge.Add(track.transform);
            GoodwoodMainBridgeDressing.Add(track.transform, mainBridge.transform, lap);
            GoodwoodStartlineBridge.Add(track.transform);

            run.staging = new GameObject("424 staging pose").transform;
            run.staging.SetParent(track.transform);
            Transform start = run.gates[0];
            Vector3 position = start.position - start.forward * 1.4f;
            Physics.SyncTransforms();
            if (!road.Raycast(new Ray(position + Vector3.up * 2f, Vector3.down), out var hit, 5f))
                throw new InvalidOperationException("Goodwood staging point needs a road collider.");
            run.staging.SetPositionAndRotation(hit.point + Vector3.up * .05f,
                Quaternion.LookRotation(Vector3.ProjectOnPlane(start.forward, hit.normal), hit.normal));
            car.transform.SetPositionAndRotation(run.staging.position, run.staging.rotation);
            var body = car.GetComponent<Rigidbody>();
            body.position = run.staging.position;
            body.rotation = run.staging.rotation;
            PrefabUtility.RecordPrefabInstancePropertyModifications(car);
            PrefabUtility.RecordPrefabInstancePropertyModifications(car.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(body);

            if (!EditorSceneManager.SaveScene(scene, ScenePath, true))
                throw new InvalidOperationException("Could not save the Goodwood scene.");
            AssetDatabase.SaveAssets();
        }

        static void RemoveCarComponent(Perrinn424CarController car, string name)
        {
            var behaviour = car.GetComponents<MonoBehaviour>().SingleOrDefault(value => value && value.GetType().Name == name);
            if (behaviour) Object.DestroyImmediate(behaviour);
        }

        static PhysicMaterial Surface(string name) =>
            AssetDatabase.LoadAssetAtPath<PhysicMaterial>(Surfaces + name + ".physicMaterial")
            ?? throw new InvalidOperationException("Missing Goodwood surface " + name);

        static MeshCollider AddMesh(Transform parent, string name, bool visible, PhysicMaterial surface)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Geometry + name + ".asset");
            if (!mesh) throw new InvalidOperationException("Missing Goodwood mesh " + name);
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.isStatic = true;
            if (visible)
            {
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(Geometry + name + ".mat");
            }
            if (!surface) return null;
            var collider = part.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            collider.sharedMaterial = surface;
            return collider;
        }

        static void Gate(GoodwoodRun run, int index, string name, Vector3 left, Vector3 right)
        {
            var gate = new GameObject(name).transform;
            gate.SetParent(run.transform);
            Vector3 width = Vector3.ProjectOnPlane(right - left, Vector3.up);
            gate.SetPositionAndRotation((left + right) * .5f, Quaternion.LookRotation(Vector3.Cross(width, Vector3.up)));
            run.gates[index] = gate;
            run.gateWidths[index] = width.magnitude;
        }
    }
}
