using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cinemachine;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Editor-only authoring. Uses the existing bounded Silverstone director without changing it.</summary>
public static class SpaTvCameraTools
{
    public const string PrefabPath = SetupSpaScene.Root + "Prefabs/Spa TV Cameras.prefab";
    public const string PathAsset = SetupSpaScene.Root + "Spa TV Centreline.asset";
    // Model chainage from the control line, not official surveyed corner coordinates.
    public static readonly float[] Starts = { 0, 520, 950, 1180, 1450, 2050, 2400, 2780, 3200, 3650, 4100, 4440, 4780, 5110, 5520, 5900, 6320, 6700 };
    static readonly string[] Titles = { "La Source", "Endurance straight", "Eau Rouge", "Raidillon", "Kemmel lower", "Kemmel upper", "Les Combes and Malmedy", "Bruxelles", "No Name", "Pouhon", "Fagnes approach", "Fagnes", "Stavelot", "Paul Frere", "Blanchimont approach", "Blanchimont", "Bus Stop approach", "Bus Stop" };
    // The existing file stores nested numeric XYZ arrays, unsupported by JsonUtility.
    public static Vector3[] ReadPoints()
    {
        var matches = System.Text.RegularExpressions.Regex.Matches(
            File.ReadAllText(SetupSpaScene.Root + "centreline.json"),
            @"\[\s*(-?[0-9.eE+]+)\s*,\s*(-?[0-9.eE+]+)\s*,\s*(-?[0-9.eE+]+)\s*\]");
        float Number(string value) => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        return matches.Cast<System.Text.RegularExpressions.Match>()
            .Select(m => new Vector3(Number(m.Groups[1].Value), Number(m.Groups[2].Value), Number(m.Groups[3].Value))).ToArray();
    }

    [MenuItem("PERRINN 424/Circuits/Spa/Author TV camera first pass")]
    public static void Author()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
            throw new InvalidOperationException("Exit Play Mode and finish builds before authoring cameras.");
        if (Enumerable.Range(0, EditorSceneManager.sceneCount).Any(i => EditorSceneManager.GetSceneAt(i).isDirty))
            throw new InvalidOperationException("Save open scenes before authoring cameras.");
        var scene = EditorSceneManager.OpenScene(SetupSpaScene.ScenePath);
        var points = ReadPoints();
        if (points.Length < 100 || points.Length > SilverstoneBroadcastDirector.MaximumReferencePoints)
            throw new InvalidDataException("Unexpected Spa centreline size.");
        var path = AssetDatabase.LoadAssetAtPath<RecordedLap>(PathAsset);
        if (!path) { path = ScriptableObject.CreateInstance<RecordedLap>(); AssetDatabase.CreateAsset(path, PathAsset); }
        path.name = "Spa TV Centreline - positions only, not a driving recording";
        path.samples = points.Select(p => new Sample { position = p, rotation = Quaternion.identity }).ToList();
        path.frequency = 0; path.lapTime = 0; path.timestamp = 0;
        EditorUtility.SetDirty(path);
        float length = 0;
        for (int i = 0; i < points.Length; i++) length += Vector3.Distance(points[i], points[(i + 1) % points.Length]);
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var controller = Object.FindObjectOfType<CameraController>();
        var physics = GameObject.Find("Spa Physics");
        if (!car || !controller || !physics) throw new InvalidOperationException("Open a complete Spa driving scene.");
        foreach (var old in Object.FindObjectsOfType<CinemachineClearShot>()) Object.DestroyImmediate(old.gameObject);
        var preview = GameObject.Find("Spa preview TV camera");
        if (preview) Object.DestroyImmediate(preview);
        var root = new GameObject("Spa TV Cameras");
        // Sibling of the moving output, so authored cameras remain fixed in world space.
        root.transform.SetParent(controller.transform, false);
        var clear = root.AddComponent<CinemachineClearShot>();
        clear.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0);
        clear.m_ActivateAfter = 0; clear.m_MinDuration = 0; clear.m_RandomizeChoice = false;
        var director = root.AddComponent<SilverstoneBroadcastDirector>();
        director.reference = path; director.shots = new SilverstoneBroadcastDirector.Shot[Starts.Length];
        Physics.SyncTransforms();
        var report = new System.Text.StringBuilder("shot,title,start_m,x,y,z,ground_clearance_m,blocked_samples,samples\n");
        var probes = AddVisibilityProbes();
        try
        {
            for (int i = 0; i < Starts.Length; i++)
            {
                float end = i + 1 < Starts.Length ? Starts[i + 1] : length;
                var position = ChoosePosition(points, length, Starts[i], end, out float height, out int blocked);
                var child = new GameObject("TV " + (i + 1).ToString("00") + " - " + Titles[i]);
                child.transform.SetParent(root.transform, false); child.transform.position = position;
                child.transform.rotation = Quaternion.LookRotation(At(points, (Starts[i] + end) * .5f, length) + Vector3.up - position);
                var camera = child.AddComponent<CinemachineVirtualCamera>();
                camera.AddCinemachineComponent<CinemachineHardLookAt>();
                camera.m_Lens.FieldOfView = 18; camera.m_Lens.NearClipPlane = .1f; camera.m_Lens.FarClipPlane = 5000; camera.Priority = 0;
                director.shots[i] = new SilverstoneBroadcastDirector.Shot { title = Titles[i], startProgress = Starts[i] / length, camera = camera };
                report.AppendLine(FormattableString.Invariant($"{i + 1},{Titles[i]},{Starts[i]},{position.x},{position.y},{position.z},{height},{blocked},25"));
            }
        }
        finally { foreach (var probe in probes) Object.DestroyImmediate(probe); }
        clear.OnTransformChildrenChanged();
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PrefabPath));
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath); Object.DestroyImmediate(root);
        Install(controller, car);
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
        Directory.CreateDirectory("evidence"); File.WriteAllText("evidence/camera-positions.csv", report.ToString());
        Debug.Log("SPA_TV_AUTHORED: 18 fixed 18-degree cameras; centreline for TV selection only.");
    }

    public static void Install(CameraController controller, Perrinn424CarController car)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (!prefab) throw new InvalidOperationException("Author Spa TV cameras first.");
        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, controller.transform);
        var com = car.transform.Find("CoM") ?? car.transform;
        var clear = root.GetComponent<CinemachineClearShot>(); clear.LookAt = com;
        var director = root.GetComponent<SilverstoneBroadcastDirector>(); director.target = com;
        director.output = controller.tvCameraSystem.GetComponent<CinemachineBrain>();
        PrefabUtility.RecordPrefabInstancePropertyModifications(clear); PrefabUtility.RecordPrefabInstancePropertyModifications(director);
        foreach (var camera in root.GetComponentsInChildren<CinemachineVirtualCamera>(true))
        { camera.LookAt = com; PrefabUtility.RecordPrefabInstancePropertyModifications(camera); }
    }

    public static Vector3 At(Vector3[] points, float station, float length)
    {
        float index = Mathf.Repeat(station, length) / 5;
        int first = Mathf.Min((int)index, points.Length - 1);
        return Vector3.Lerp(points[first], points[(first + 1) % points.Length], index - first);
    }

    // Include scenery missing from driving collision meshes. Cutout cards are
    // conservatively opaque here, steering positions away from foliage entirely.
    public static List<GameObject> AddVisibilityProbes()
    {
        var probes = new List<GameObject>();
        foreach (var filter in GameObject.Find("Spa Graphics").GetComponentsInChildren<MeshFilter>())
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            if (!renderer || !renderer.enabled || renderer.sharedMaterials.All(m => m && m.HasProperty("_Mode") && m.GetFloat("_Mode") == 3)) continue;
            var probe = new GameObject("Temporary TV sightline probe") { hideFlags = HideFlags.HideAndDontSave };
            probe.transform.SetParent(filter.transform, false);
            probe.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
            probes.Add(probe);
        }
        Physics.SyncTransforms();
        return probes;
    }

    public static bool IsGround(RaycastHit hit)
    {
        if (hit.normal.y <= .6f) return false;
        string name = hit.transform.name == "Temporary TV sightline probe" ? hit.transform.parent.name : hit.transform.name;
        return name.StartsWith("1GRASS") || name.StartsWith("1SAND") || name.StartsWith("1CONCRETE")
            || name.StartsWith("1ASTRO") || name.StartsWith("GRASS") || name.StartsWith("GROUND_") || name.StartsWith("SAND_");
    }

    static Vector3 ChoosePosition(Vector3[] points, float length, float start, float end, out float bestHeight, out int bestBlocked)
    {
        Vector3 best = Vector3.zero; float bestScore = float.PositiveInfinity; bestHeight = 0; bestBlocked = 25;
        // Finite one-off Editor search: 480 candidates x 25 sightlines per shot. No runtime raycasts.
        foreach (float fraction in new[] { .1f, .3f, .5f, .7f, .9f, 1.05f })
        {
            float station = Mathf.LerpUnclamped(start, end, fraction);
            var centre = At(points, station, length);
            var forward = At(points, station + 8, length) - At(points, station - 8, length);
            var right = Vector3.Cross(Vector3.up, forward).normalized;
            foreach (float offset in new[] { -110f, -80f, -55f, -35f, -22f, -14f, -12f, -10f, 10f, 12f, 14f, 22f, 35f, 55f, 80f, 110f })
            {
                var basePoint = centre + right * offset;
                if (points.Min(p => new Vector2(p.x - basePoint.x, p.z - basePoint.z).sqrMagnitude) < 81) continue;
                var floors = Physics.RaycastAll(basePoint + Vector3.up * 60, Vector3.down, 120, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    .Where(h => IsGround(h) && Mathf.Abs(h.point.y - centre.y) < 30)
                    .OrderBy(h => Mathf.Abs(h.point.y - centre.y)).ToArray();
                if (floors.Length == 0) continue;
                foreach (float height in new[] { 4f, 7f, 10f, 14f, 20f })
                {
                    var position = floors[0].point + Vector3.up * height;
                    int blocked = 0; float nearest = float.PositiveInfinity, farthest = 0;
                    for (int sample = 0; sample < 25; sample++)
                    {
                        // Include the existing director's boundary margin and ordinary cut delay.
                        var target = At(points, Mathf.Lerp(start - 10, end + 100, sample / 24f), length) + Vector3.up * .8f;
                        var delta = target - position; float distance = delta.magnitude;
                        nearest = Mathf.Min(nearest, distance); farthest = Mathf.Max(farthest, distance);
                        if (Physics.Raycast(position, delta / distance, out var hit, distance - .6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                            && !hit.transform.GetComponentInParent<Perrinn424CarController>()) blocked++;
                    }
                    float score = blocked * 10000 + Mathf.Max(0, 22 - nearest) * 100 + height * 4 + Mathf.Abs(offset) * .25f + farthest * .025f;
                    if (score >= bestScore) continue;
                    bestScore = score; best = position; bestHeight = height; bestBlocked = blocked;
                }
            }
        }
        if (float.IsPositiveInfinity(bestScore)) throw new InvalidOperationException("No grounded camera candidate for station " + start);
        return best;
    }
}
