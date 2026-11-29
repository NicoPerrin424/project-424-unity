using System;
using System.IO;
using System.Linq;
using Cinemachine;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;
using Path = System.IO.Path;

public static class SetupSpaScene
{
    public const string ScenePath = "Assets/Scenes/424 Spa Scene.unity";
    public const string Root = "Assets/Locations/Spa/";
    public const string ReferencePath = Root + "Spa reference.asset";
    [Serializable] public class TextureEntry { public string material, texture; public int mode; }
    [Serializable] public class TextureMap { public TextureEntry[] entries; }

    [MenuItem("PERRINN 424/Circuits/Spa/Rebuild Spa driving scene")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode first.");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var reference = AssetDatabase.LoadAssetAtPath<RecordedLap>(ReferencePath);
        if (!reference || reference.Count < 2) throw new InvalidOperationException("Missing Spa reference lap.");
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach (string name in new[] { "Silverstone Graphics", "Silverstone Physics", "Silverstone TV Cameras" }) Remove(name);
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        car.name = "PERRINN 424 Spa";
        var ground = GameObject.Find("Silverstone Ground Materials");
        Unpack(ground); ground.name = "Spa Ground Materials";
        var timer = Object.FindObjectOfType<LapTimer>();
        Unpack(timer.gameObject);
        for (int i = timer.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(timer.transform.GetChild(i).gameObject);
        timer.name = "Spa Timing";
        timer.startCounting = false;
        // Replace inherited driving references with Spa; keep other circuit benchmarks cleared.
        var autopilot = car.GetComponentInChildren<Autopilot>(true);
        foreach (var behaviour in car.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!behaviour) continue;
            var serialized = new SerializedObject(behaviour);
            var property = serialized.GetIterator();
            while (property.Next(true))
                if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue is RecordedLap)
                    property.objectReferenceValue = null;
            if (behaviour == autopilot) serialized.FindProperty("autoStart").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (behaviour.GetType().Name == "PerformanceBenchmarkController" || behaviour is PerformanceBenchmarkTelemetryProvider) behaviour.enabled = false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
        }
        autopilot.recordedLap = reference;
        var pathDrawer = car.GetComponentInChildren<PathDrawer>(true);
        pathDrawer.recordedLap = reference;
        PrefabUtility.RecordPrefabInstancePropertyModifications(autopilot);
        PrefabUtility.RecordPrefabInstancePropertyModifications(pathDrawer);
        var aero = car.GetComponentInChildren<Perrinn424Aerodynamics>(true);
        var aeroData = new SerializedObject(aero); aeroData.FindProperty("noDRSSegment").ClearArray(); aeroData.ApplyModifiedPropertiesWithoutUndo();
        var regen = car.GetComponentInChildren<Perrinn424RegenPower>(true);
        var regenData = new SerializedObject(regen); regenData.FindProperty("regenPowerSegments").ClearArray(); regenData.ApplyModifiedPropertiesWithoutUndo();
        var limiter = new SerializedObject(car.GetComponentInChildren<Perrinn424SpeedLimiter>(true));
        limiter.FindProperty("speedLimiterSegments").ClearArray(); limiter.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(aero);
        PrefabUtility.RecordPrefabInstancePropertyModifications(regen);
        PrefabUtility.RecordPrefabInstancePropertyModifications(limiter.targetObject);

        var graphics = InstantiateModel("Spa_Graphics", "Spa Graphics");
        foreach (var renderer in graphics.GetComponentsInChildren<MeshRenderer>())
            GameObjectUtility.SetStaticEditorFlags(renderer.gameObject, StaticEditorFlags.BatchingStatic);
        var physics = InstantiateModel("Spa_Physics", "Spa Physics");
        foreach (var filter in physics.GetComponentsInChildren<MeshFilter>())
        {
            var name = filter.name;
            string surface = name.StartsWith("1ROAD_") || name == "1ROADPIT" || name == "1ROADOFF" ? "Asphalt" :
                name.StartsWith("1KERB") ? "Concrete" : name.StartsWith("1GRASS") ? "Grass" :
                name.StartsWith("1SAND") ? "Gravel Trap" : name.StartsWith("1WALL") ? "Metal Barrier" :
                name.StartsWith("1ASTRO") ? "Offroad" : "Concrete";
            var material = AssetDatabase.LoadAssetAtPath<PhysicMaterial>("Assets/Vehicle Physics Pro/Sample Assets/Physic Materials/" + surface + ".physicMaterial");
            if (!material) throw new InvalidOperationException("Missing physical surface " + surface);
            var collider = filter.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh = filter.sharedMesh; collider.sharedMaterial = material;
            Object.DestroyImmediate(filter.GetComponent<MeshRenderer>());
        }
        var limits = new SerializedObject(car.GetComponent<Perrinn424CollisionPenalty>());
        limits.FindProperty("trackLimitsSurface").objectReferenceValue = physics.transform;
        limits.FindProperty("trackLimitsColliderPrefix").stringValue = "1ROAD_";
        limits.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(limits.targetObject);
        Physics.SyncTransforms();
        var layout = SpaTimingAuthoring.Apply(timer, physics.transform);
        var pose = layout.spawn;
        var roadHits = physics.GetComponentsInChildren<MeshCollider>().Where(c => c.name.StartsWith("1ROAD_")).ToArray();
        var ray = new Ray(pose.position + Vector3.up * 5, Vector3.down);
        var contacts = roadHits.Select(c => { bool valid = c.Raycast(ray, out var contact, 10); return (valid, contact); }).Where(h => h.valid).ToArray();
        if (contacts.Length == 0) throw new InvalidOperationException("Spa staging point needs a verified legal-road surface.");
        var hit = contacts.OrderBy(h => h.contact.distance).First().contact;
        var forward = Vector3.ProjectOnPlane(pose.forward, hit.normal).normalized;
        car.transform.SetPositionAndRotation(hit.point + Vector3.up * .06f, Quaternion.LookRotation(forward, hit.normal));
        Perrinn424.EditorTools.CircuitAltitudeTools.Apply(aero, "spa-francorchamps");
        PrefabUtility.RecordPrefabInstancePropertyModifications(aero);
        var body = car.GetComponent<Rigidbody>(); body.position = car.transform.position; body.rotation = car.transform.rotation;
        PrefabUtility.RecordPrefabInstancePropertyModifications(car.transform); PrefabUtility.RecordPrefabInstancePropertyModifications(body);
        var controller = Object.FindObjectOfType<CameraController>(); controller.name = "PERRINN Camera Controller Spa";
        SpaTvCameraTools.Install(controller, car);
        Directory.CreateDirectory(Root + "Materials");
        ConfigureMaterials(graphics);
        SpaSurfacePatch.Apply(graphics, physics);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        SpaGraphicsOptimization.Apply400();
        Debug.Log("SPA_SCENE_CREATED " + ScenePath);
    }

    static GameObject InstantiateModel(string file, string name)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "Geometry/" + file + ".fbx");
        if (!prefab) throw new InvalidOperationException("Restore Spa geometry first.");
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        instance.name = name; return instance;
    }
    static void Unpack(GameObject go)
    {
        if (go && PrefabUtility.IsPartOfPrefabInstance(go))
            PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(go), PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
    }
    static void Remove(string name) { var go = GameObject.Find(name); if (go) { Unpack(go); Object.DestroyImmediate(go); } }

    [MenuItem("PERRINN 424/Circuits/Spa/Repair surface materials")]
    public static void RepairSurfaceMaterials()
    {
        var graphics = GameObject.Find("Spa Graphics");
        if (!graphics) throw new InvalidOperationException("Open the Spa scene first.");
        ConfigureMaterials(graphics);
        SpaSurfacePatch.Apply(graphics, GameObject.Find("Spa Physics"));
        AssetDatabase.SaveAssets();
    }

    static void ConfigureMaterials(GameObject graphics)
    {
        var map = JsonUtility.FromJson<TextureMap>(File.ReadAllText(Root + "texture-map.json"));
        var materials = graphics.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).Distinct().ToArray();
        foreach (var original in materials)
        {
            var entry = map.entries.Single(e => e.material == original.name);
            string path = Root + "Materials/" + original.name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material) { material = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(material, path); }
            material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "Textures/" + entry.texture);
            if (!material.mainTexture) throw new InvalidOperationException("Missing mapped texture " + entry.texture);
            material.color = entry.mode == 2 ? new Color(1, 1, 1, .22f) : Color.white;
            material.SetFloat("_Glossiness", entry.mode == 2 ? .5f : .08f);
            material.SetFloat("_Mode", entry.mode == 2 ? 3 : entry.mode == 1 ? 1 : 0);
            material.SetInt("_SrcBlend", (int)(entry.mode == 2 ? BlendMode.One : BlendMode.One));
            material.SetInt("_DstBlend", (int)(entry.mode == 2 ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            material.SetInt("_ZWrite", entry.mode == 2 ? 0 : 1);
            material.SetFloat("_Cutoff", .5f);
            material.DisableKeyword("_ALPHATEST_ON"); material.DisableKeyword("_ALPHABLEND_ON"); material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            if (entry.mode == 1) material.EnableKeyword("_ALPHATEST_ON");
            if (entry.mode == 2) material.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            material.SetOverrideTag("RenderType", entry.mode == 2 ? "Transparent" : entry.mode == 1 ? "TransparentCutout" : "Opaque");
            material.renderQueue = entry.mode == 2 ? 3000 : entry.mode == 1 ? 2450 : -1;
            EditorUtility.SetDirty(material);
            foreach (var renderer in graphics.GetComponentsInChildren<MeshRenderer>())
            {
                renderer.sharedMaterials = renderer.sharedMaterials.Select(m => m == original ? material : m).ToArray();
                if (entry.mode == 2 && renderer.sharedMaterials.Contains(material)) GameObjectUtility.SetStaticEditorFlags(renderer.gameObject, 0);
            }
        }
        foreach (var renderer in graphics.GetComponentsInChildren<MeshRenderer>())
        {
            string name = renderer.name;
            if ((name.StartsWith("START_") && name != "START_OFF" && name != "STARTLIGHT_POLES") || (name.StartsWith("LED_") && name != "LED_OFF") || name == "MSH_PIT_GREEN" || name == "MSH_PIT_RED") renderer.gameObject.SetActive(false);
            if (name.StartsWith("ROAD_") || name.StartsWith("LINE_")) renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    public static void Capture(string variant)
    {
        string output = Environment.GetEnvironmentVariable("SPA_EVIDENCE") ?? "/tmp/perrinn-spa-review/evidence";
        Directory.CreateDirectory(output);
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var camera = new GameObject("Spa inspection camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.Skybox; camera.allowHDR = true; camera.nearClipPlane = .1f; camera.farClipPlane = 5000;
        foreach (var view in new[] { "overview", "road", "cockpit" })
        {
            if (view == "overview") { camera.transform.position = new Vector3(-120, 1550, 800); camera.transform.rotation = Quaternion.Euler(90, 0, 0); camera.orthographic = true; camera.orthographicSize = 1300; }
            else { camera.orthographic = false; camera.fieldOfView = 70; camera.transform.position = car.transform.TransformPoint(view == "road" ? new Vector3(0, 4, -12) : Perrinn424CadDriverPose.NewEye); camera.transform.rotation = car.transform.rotation; }
            var target = new RenderTexture(1440, 900, 24); var pixels = new Texture2D(1440, 900, TextureFormat.RGB24, false);
            var previous = RenderTexture.active; camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, 1440, 900), 0, 0); pixels.Apply();
            File.WriteAllBytes(Path.Combine(output, variant + "-" + view + ".png"), pixels.EncodeToPNG());
            camera.targetTexture = null; RenderTexture.active = previous; Object.DestroyImmediate(pixels); Object.DestroyImmediate(target);
        }
        Object.DestroyImmediate(camera.gameObject);
    }
}
