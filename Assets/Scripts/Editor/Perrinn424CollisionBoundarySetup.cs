using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Perrinn424.EditorTools
{
    /// <summary>Author and review the approved Onshape body boundary, without track changes.</summary>
    public static class Perrinn424CollisionBoundarySetup
    {
        const string BasePath = "Assets/424 Setups/PERRINN 424 base.prefab";
        const string CarPath = "Assets/424 Setups/PERRINN 424 Nordschleife.prefab";
        // Onshape millimetres: X rearward, Y lateral, Z up.
        // Existing CAD import maps these to Unity metres (-Y, Z, -X).
        public static readonly Vector3 Center = new Vector3(0, .548f, -1.2725f);
        public static readonly Vector3 Size = new Vector3(1.9f, .846f, 4.945f);

        [MenuItem("PERRINN 424/Development/Car/Collisions/Apply approved box", priority = 181)]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before authoring the boundary.");
            var root = PrefabUtility.LoadPrefabContents(BasePath);
            try
            {
                var group = root.transform.Find("Collider");
                if (group == null) throw new InvalidOperationException("Body collider group is missing.");
                var old = group.GetComponentsInChildren<MeshCollider>(true);
                var material = old.Length > 0 ? old[0].sharedMaterial : group.GetComponent<BoxCollider>()?.sharedMaterial;
                foreach (var mesh in old)
                {
                    if (mesh.transform.parent != group || mesh.GetComponents<Component>().Length != 2)
                        throw new InvalidOperationException("Unexpected body collider hierarchy; inspect before replacing.");
                    UnityEngine.Object.DestroyImmediate(mesh.gameObject);
                }
                var box = group.GetComponent<BoxCollider>();
                if (box == null) box = group.gameObject.AddComponent<BoxCollider>();
                box.center = Center;
                box.size = Size;
                box.sharedMaterial = material;
                box.isTrigger = false;
                box.enabled = true;
                PrefabUtility.SaveAsPrefabAsset(root, BasePath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            Validate();
        }

        [MenuItem("PERRINN 424/Development/Car/Collisions/Validate box", priority = 182)]
        public static void Validate()
        {
            foreach (string path in new[] { BasePath, CarPath })
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var group = root.transform.Find("Collider");
                    var colliders = group.GetComponentsInChildren<Collider>(true);
                    if (colliders.Length != 1 || !(colliders[0] is BoxCollider box)
                        || !box.enabled || box.isTrigger || box.sharedMaterial == null
                        || Vector3.Distance(box.center, Center) > .000001f
                        || Vector3.Distance(box.size, Size) > .000001f
                        || group.localPosition != Vector3.zero || group.localRotation != Quaternion.identity
                        || group.localScale != Vector3.one)
                        throw new InvalidOperationException("Unexpected physical boundary: " + path);
                    var probe = new GameObject("Contact probe");
                    try
                    {
                        var sphere = probe.AddComponent<SphereCollider>();
                        sphere.radius = .01f;
                        // Side and end contacts must register; the central floor below 125 mm must not.
                        foreach (var point in new[] { new Vector3(.95f, .5f, 0), new Vector3(-.95f, .5f, 0),
                            new Vector3(0, .5f, 1.2f), new Vector3(0, .5f, -3.745f) })
                            AssertContact(box, sphere, point, true);
                        AssertContact(box, sphere, new Vector3(0, .10f, 0), false);
                    }
                    finally { UnityEngine.Object.DestroyImmediate(probe); }
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            Debug.Log("424_COLLISION_BOUNDARY_PASS: Onshape X[-1200,3745] Y[-950,950] Z[125,971] mm");
        }

        static void AssertContact(BoxCollider box, SphereCollider probe, Vector3 point, bool expected)
        {
            bool contact = Physics.ComputePenetration(box, Vector3.zero, Quaternion.identity,
                probe, point, Quaternion.identity, out _, out _);
            if (contact != expected) throw new InvalidOperationException("Unexpected body contact at " + point);
        }

        [MenuItem("PERRINN 424/Development/Car/Collisions/Render box", priority = 183)]
        public static void Render()
        {
            string output = Environment.GetEnvironmentVariable("DRIVE424_COLLISION_REVIEW");
            if (string.IsNullOrEmpty(output)) output = "Temp/CollisionBoundaryReview";
            Directory.CreateDirectory(output);
            var car = PrefabUtility.LoadPrefabContents(CarPath);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                foreach (var source in car.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string path = AnimationUtility.CalculateTransformPath(source.transform, car.transform);
                    var filter = source.GetComponent<MeshFilter>();
                    if (!source.enabled || !source.gameObject.activeInHierarchy || filter == null
                        || filter.sharedMesh == null || path.Contains("LOD1")
                        || !(path.StartsWith("424 Onshape Body/") || path.StartsWith("Meshes/Perrinn 424 V2/Wheel"))) continue;
                    var copy = new GameObject(source.name);
                    SceneManager.MoveGameObjectToScene(copy, scene);
                    var matrix = car.transform.worldToLocalMatrix * source.transform.localToWorldMatrix;
                    copy.transform.SetPositionAndRotation(matrix.GetColumn(3), matrix.rotation);
                    copy.transform.localScale = matrix.lossyScale;
                    copy.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    copy.AddComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;
                }
                var lightObject = new GameObject("Review light");
                SceneManager.MoveGameObjectToScene(lightObject, scene);
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.4f;
                light.transform.rotation = Quaternion.Euler(45, -35, 0);
                var fillObject = new GameObject("Fill light");
                SceneManager.MoveGameObjectToScene(fillObject, scene);
                var fill = fillObject.AddComponent<Light>();
                fill.type = LightType.Directional;
                fill.intensity = .7f;
                fill.transform.rotation = Quaternion.Euler(30, 145, 0);
                var cameraObject = new GameObject("Boundary review camera");
                SceneManager.MoveGameObjectToScene(cameraObject, scene);
                var camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.91f, .93f, .95f);
                camera.orthographic = true;
                camera.nearClipPlane = .01f;
                camera.farClipPlane = 50;
                camera.scene = scene;
                DrawView(camera, output, "perspective", new Vector3(6, 4, 5), Vector3.up, 2.0f, 1800, 950);
                DrawView(camera, output, "side", new Vector3(10, 0, 0), Vector3.up, 1.65f, 1500, 800);
                DrawView(camera, output, "top", new Vector3(0, 10, 0), Vector3.right, 1.65f, 1500, 800);
                Debug.Log("Collision boundary images: " + Path.GetFullPath(output));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                PrefabUtility.UnloadPrefabContents(car);
            }
        }

        static void DrawView(Camera camera, string output, string name, Vector3 offset, Vector3 up, float size, int width, int height)
        {
            var target = new Vector3(0, .43f, -1.385f);
            camera.transform.position = target + offset;
            camera.transform.rotation = Quaternion.LookRotation(-offset, up);
            camera.orthographicSize = size;
            var texture = new RenderTexture(width, height, 24);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            var old = RenderTexture.active;
            try
            {
                camera.targetTexture = texture;
                camera.Render();
                RenderTexture.active = texture;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                var corners = new Vector3[8];
                for (int i = 0; i < 8; i++)
                    corners[i] = Center + Vector3.Scale(Size * .5f,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                // Draw all twelve edges over the graphic so hidden sides remain reviewable.
                for (int i = 0; i < 8; i++)
                    foreach (int axis in new[] { 1, 2, 4 })
                        if ((i & axis) == 0) DrawLine(pixels, camera.WorldToScreenPoint(corners[i]), camera.WorldToScreenPoint(corners[i | axis]));
                pixels.Apply();
                File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = old;
                texture.Release();
                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }

        static void DrawLine(Texture2D texture, Vector3 a, Vector3 b)
        {
            int steps = Mathf.CeilToInt(Vector2.Distance(a, b));
            for (int i = 0; i <= steps; i++)
            {
                var point = Vector3.Lerp(a, b, steps == 0 ? 0 : (float)i / steps);
                for (int x = -2; x <= 2; x++)
                    for (int y = -2; y <= 2; y++)
                    {
                        int px = Mathf.RoundToInt(point.x) + x, py = Mathf.RoundToInt(point.y) + y;
                        if (px >= 0 && py >= 0 && px < texture.width && py < texture.height)
                            texture.SetPixel(px, py, new Color(.02f, .5f, .75f));
                    }
            }
        }

        public static void ApplyAndReview()
        {
            Apply();
            Perrinn424CollisionAudit.Export();
            Render();
            Perrinn424CadProductionValidator.Run();
        }
    }
}
