using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VehiclePhysics.Timing;

namespace Perrinn424.EditorTools
{
    /// <summary>Saved HUD assets and checks for the 6 November 2026 Onshape VR display.</summary>
    public static class Perrinn424HudSetup
    {
        public const string DisplayPath = "Assets/Features/Onboard Displays/Onboard VR Display.prefab";
        public const string CarPath = "Assets/424 Setups/PERRINN 424 Nordschleife.prefab";
        const string TargetPath = "Assets/Features/Onboard Displays/Onboard VR Display RenderTarget.renderTexture";
        const string MeshDirectory = "Assets/424 3D Model/Onboard Dashboards/VR Dashboard";
        const string ScreenPath = MeshDirectory + "/Onshape HUD.prefab";
        public static readonly Vector3 FaceCentre = new Vector3(0, .849720463f, -.871691676f);
        public static readonly Quaternion FaceRotation = Quaternion.Euler(-18.765837334f, 0, 0);
        static readonly Color LabelColour = new Color32(167, 176, 184, 255);

        [MenuItem("PERRINN/Update HUD from approved layout")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode before updating saved HUD assets.");
            BuildScreen();
            BuildDisplay();
            var car = PrefabUtility.LoadPrefabContents(CarPath);
            try
            {
                var group = car.transform.Find("Onboard VR Dashboard");
                if (group == null) throw new InvalidOperationException("HUD group is missing.");
                var old = group.Find("VR Dashboard");
                if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
                var screen = group.Find("Onshape HUD");
                if (screen == null) screen = ((GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ScreenPath), group)).transform;
                screen.localPosition = FaceCentre;
                screen.localRotation = FaceRotation;
                screen.localScale = Vector3.one;

                var ui = group.GetComponentInChildren<OnboardHudDisplay>(true);
                // Remove obsolete overrides for the previous map, sector row and telemetry UI.
                var uiRoot = PrefabUtility.GetNearestPrefabInstanceRoot(ui.gameObject);
                PrefabUtility.SetPropertyModifications(uiRoot,
                    (PrefabUtility.GetPropertyModifications(uiRoot) ?? new PropertyModification[0])
                    .Where(m => m.target != null && (m.target is Transform t && t.parent == null || m.target is GameObject g && g.transform.parent == null)).ToArray());
                uiRoot.transform.localPosition = new Vector3(0, -10, 0);
                uiRoot.transform.localRotation = Quaternion.identity;
                uiRoot.transform.localScale = Vector3.one;
                PrefabUtility.RecordPrefabInstancePropertyModifications(uiRoot.transform);
                PrefabUtility.SaveAsPrefabAsset(car, CarPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(car); }
            AssetDatabase.SaveAssets();
            Validate();
        }

        static void BuildDisplay()
        {
            var target = AssetDatabase.LoadAssetAtPath<RenderTexture>(TargetPath);
            target.Release();
            target.width = 1536;
            target.height = 256;
            EditorUtility.SetDirty(target);
            var root = PrefabUtility.LoadPrefabContents(DisplayPath);
            try
            {
                var canvas = root.GetComponentInChildren<Canvas>(true);
                var display = canvas.transform.Find("Display") as RectTransform;
                foreach (var component in display.GetComponents<MonoBehaviour>()) UnityEngine.Object.DestroyImmediate(component);
                for (int i = display.childCount - 1; i >= 0; --i) UnityEngine.Object.DestroyImmediate(display.GetChild(i).gameObject);
                Place(display, 0, 0, 1536, 256);
                var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
                background.layer = 9;
                background.transform.SetParent(display, false);
                Place((RectTransform)background.transform, 0, 0, 1536, 256);
                background.GetComponent<Image>().color = new Color32(8, 11, 13, 255);
                background.GetComponent<Image>().raycastTarget = false;
                var hud = display.gameObject.AddComponent<OnboardHudDisplay>();
                string[] labels = { "THROTTLE", "BRAKE", "T BATT" };
                Text[] readouts = new Text[3];
                for (int row = 0; row < 3; ++row)
                {
                    float y = 76 + row * 56;
                    Text(display, labels[row] + " Label", labels[row], 24, y, 206, 48, 30, TextAnchor.MiddleLeft, LabelColour);
                    readouts[row] = Text(display, labels[row] + " Value", "--", 230, y, 130, 48, 34, TextAnchor.MiddleRight, Color.white);
                    Text(display, labels[row] + " Unit", row == 2 ? "°C" : "%", 372, y, 44, 48, 28, TextAnchor.MiddleLeft, LabelColour);
                }
                hud.throttle = readouts[0];
                hud.brake = readouts[1];
                hud.batteryTemperature = readouts[2];
                ConfigureHeadsetLevel(hud);
                var cameraView = new GameObject("Rear Camera", typeof(RectTransform), typeof(RawImage));
                cameraView.layer = 9;
                cameraView.transform.SetParent(display, false);
                // Both this image and its existing source render target have a 3:1 aspect.
                Place((RectTransform)cameraView.transform, 430.08f, 0, 768, 256);
                hud.rearView = cameraView.GetComponent<RawImage>();
                hud.rearView.texture = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/Features/Utilities/Runtime/Camera/Content/Onboard Camera.renderTexture");
                hud.rearView.raycastTarget = false;
                ConfigureReferenceColumn(hud);
                var camera = root.GetComponentInChildren<Camera>(true);
                camera.targetTexture = target;
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.backgroundColor = Color.black;
                camera.nearClipPlane = .01f;
                camera.farClipPlane = 100;
                canvas.planeDistance = 10;
                canvas.GetComponent<CanvasScaler>().scaleFactor = 1;
                PrefabUtility.SaveAsPrefabAsset(root, DisplayPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        [MenuItem("PERRINN/Update HUD headset level")]
        public static void UpdateHeadsetLevel()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode before updating saved HUD assets.");
            var root = PrefabUtility.LoadPrefabContents(DisplayPath);
            try
            {
                ConfigureHeadsetLevel(root.GetComponentInChildren<OnboardHudDisplay>(true));
                PrefabUtility.SaveAsPrefabAsset(root, DisplayPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            Validate();
        }

        static void ConfigureHeadsetLevel(OnboardHudDisplay hud)
        {
            var display = hud.transform;
            foreach (string name in new[] { "HEAD LEVEL Label", "HEAD LEVEL Value", "HEAD LEVEL Unit" })
            {
                var old = display.Find(name);
                if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            }
            Text(display, "HEAD LEVEL Label", "HEAD LEVEL", 24, 20, 206, 48, 30, TextAnchor.MiddleLeft, LabelColour);
            hud.headsetLevel = Text(display, "HEAD LEVEL Value", "--", 230, 20, 130, 48, 34, TextAnchor.MiddleRight, LabelColour);
            hud.headsetLevelUnit = Text(display, "HEAD LEVEL Unit", "°", 372, 20, 44, 48, 28, TextAnchor.MiddleLeft, LabelColour);
            string[] rows = { "THROTTLE", "BRAKE", "T BATT" };
            for (int row = 0; row < rows.Length; ++row)
                foreach (string suffix in new[] { " Label", " Value", " Unit" })
                {
                    var rect = (RectTransform)display.Find(rows[row] + suffix);
                    Place(rect, rect.anchoredPosition.x, 76 + row * 56, rect.sizeDelta.x, 48);
                }
        }

        [MenuItem("PERRINN/Update HUD reference column")]
        public static void UpdateReferenceColumn()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode before updating saved HUD assets.");
            var root = PrefabUtility.LoadPrefabContents(DisplayPath);
            try
            {
                ConfigureReferenceColumn(root.GetComponentInChildren<OnboardHudDisplay>(true));
                PrefabUtility.SaveAsPrefabAsset(root, DisplayPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            Validate();
        }

        static void ConfigureReferenceColumn(OnboardHudDisplay hud)
        {
            var display = hud.transform;
            foreach (string name in new[] { "FPS Label", "FPS Value", "Reference Lap Label", "Reference Lap Value", "Recorded Date Label", "Recorded Date Value", "Ideal Lap Label", "Ideal Lap Value", "Current Label", "Current Value" })
            {
                var old = display.Find(name);
                if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            }
            Text(display, "FPS Label", "FPS", 1226, 20, 112, 48, 22, TextAnchor.MiddleLeft, LabelColour);
            hud.framesPerSecond = Text(display, "FPS Value", "--", 1346, 20, 166, 48, 28, TextAnchor.MiddleRight, Color.white);
            Text(display, "Reference Lap Label", "Reference", 1226, 76, 112, 48, 22, TextAnchor.MiddleLeft, LabelColour);
            hud.referenceLap = Text(display, "Reference Lap Value", "--:--.---", 1346, 76, 166, 48, 28, TextAnchor.MiddleRight, Color.white);
            Text(display, "Recorded Date Label", "Recorded", 1226, 132, 112, 48, 22, TextAnchor.MiddleLeft, LabelColour);
            hud.recordedDate = Text(display, "Recorded Date Value", "--", 1346, 132, 166, 48, 26, TextAnchor.MiddleRight, Color.white);
            Text(display, "Current Label", "Current", 1226, 188, 112, 48, 22, TextAnchor.MiddleLeft, LabelColour);
            hud.idealLap = Text(display, "Current Value", "--:--.---", 1346, 188, 166, 48, 28, TextAnchor.MiddleRight, Color.white);
        }

        static Text Text(Transform parent, string name, string value, float x, float y, float width, float height, int size, TextAnchor alignment, Color colour)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.layer = 9;
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, width, height);
            var text = go.GetComponent<Text>();
            text.font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Vehicle Physics Pro/Sample Assets/Art/Fonts/Play-Regular.ttf");
            text.fontSize = size;
            text.alignment = alignment;
            text.color = colour;
            text.raycastTarget = false;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.text = value;
            return text;
        }

        static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
        }

        static void BuildScreen()
        {
            // CAD face: 300 x 50 mm, four 5 mm radii, 5 mm extrusion.
            var contour = new List<Vector3>();
            Vector2[] centres = { new Vector2(.145f, .020f), new Vector2(-.145f, .020f), new Vector2(-.145f, -.020f), new Vector2(.145f, -.020f) };
            for (int corner = 0; corner < 4; ++corner)
                for (int step = 0; step <= 12; ++step)
                {
                    float a = (corner * 90 + step * 7.5f) * Mathf.Deg2Rad;
                    contour.Add(new Vector3(centres[corner].x + .005f * Mathf.Cos(a), centres[corner].y + .005f * Mathf.Sin(a), 0));
                }
            var front = new Mesh { name = "Onshape HUD face 300x50mm R5" };
            front.vertices = new[] { Vector3.zero }.Concat(contour).ToArray();
            front.uv = front.vertices.Select(v => new Vector2(v.x / .300f + .5f, v.y / .050f + .5f)).ToArray();
            var triangles = new List<int>();
            for (int i = 0; i < contour.Count; ++i) triangles.AddRange(new[] { 0, (i + 1) % contour.Count + 1, i + 1 });
            front.triangles = triangles.ToArray();
            front.RecalculateNormals(); front.RecalculateBounds();
            var frameVertices = new List<Vector3>();
            triangles.Clear();
            for (int i = 0; i < contour.Count; ++i)
            {
                int next = (i + 1) % contour.Count;
                int start = frameVertices.Count;
                frameVertices.AddRange(new[] { contour[i], contour[next], contour[i] + Vector3.forward * .005f, contour[next] + Vector3.forward * .005f });
                triangles.AddRange(new[] { start, start + 1, start + 2, start + 1, start + 3, start + 2 });
            }
            int back = frameVertices.Count;
            frameVertices.Add(new Vector3(0, 0, .005f));
            frameVertices.AddRange(contour.Select(v => v + Vector3.forward * .005f));
            for (int i = 0; i < contour.Count; ++i) triangles.AddRange(new[] { back, back + i + 1, back + (i + 1) % contour.Count + 1 });
            var frame = new Mesh { name = "Onshape HUD case 5mm" };
            frame.vertices = frameVertices.ToArray(); frame.triangles = triangles.ToArray();
            frame.RecalculateNormals(); frame.RecalculateBounds();
            SaveMesh(front, MeshDirectory + "/Onshape HUD Face.asset");
            SaveMesh(frame, MeshDirectory + "/Onshape HUD Case.asset");
            var root = new GameObject("Onshape HUD");
            root.layer = LayerMask.NameToLayer("Vehicles");
            try
            {
                AddMesh(root.transform, "LCD Screen", MeshDirectory + "/Materials/VR LCD Screen.mat");
                AddMesh(root.transform, "Frame", "Assets/424 3D Model/Onboard Dashboards/Mini Dashboard/Materials/Black Plastic.mat");
                PrefabUtility.SaveAsPrefabAsset(root, ScreenPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        static void SaveMesh(Mesh mesh, string path)
        {
            var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (old == null) AssetDatabase.CreateAsset(mesh, path);
            else { EditorUtility.CopySerialized(mesh, old); UnityEngine.Object.DestroyImmediate(mesh); }
        }

        static void AddMesh(Transform parent, string name, string material)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshDirectory + (name == "Frame" ? "/Onshape HUD Case.asset" : "/Onshape HUD Face.asset"));
            go.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(material);
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.GetComponent<MeshRenderer>().receiveShadows = false;
        }

        [MenuItem("PERRINN/Validate HUD")]
        public static void Validate()
        {
            var report = new List<string>();
            foreach (string path in new[] { CarPath })
            {
                var car = PrefabUtility.LoadPrefabContents(path);
                try { Check(car); report.Add("PASS " + path); }
                finally { PrefabUtility.UnloadPrefabContents(car); }
            }
            if (OnboardHudDisplay.FormatReading(float.NaN, true) != "--" || OnboardHudDisplay.FormatReading(.56f, true) != "56" || OnboardHudDisplay.FormatReading(38.2f, false) != "38.2") throw new Exception("HUD reading formatting failed.");
            var lap = new LapTime(sectors: 3);
            lap.SetSectorsMs(new[] { 62089, 53352, 55230 });
            if (OnboardHudDisplay.FormatIdealLap(lap, 3) != "2:50.671") throw new Exception("Ideal lap sector sum failed.");
            lap.SetSector(1, 0);
            if (OnboardHudDisplay.FormatIdealLap(lap, 3) != "--:--.---") throw new Exception("Incomplete ideal lap should be unavailable.");
            report.Add("PASS live value formatting and complete/partial ideal laps");
            if (OnboardHudDisplay.FormatReferenceLap(299.640f) != "4:59.640" || OnboardHudDisplay.FormatReferenceLap(float.NaN) != "--:--.---" || OnboardHudDisplay.FormatReferenceLap(0) != "--:--.---") throw new Exception("Reference lap formatting failed.");
            if (OnboardHudDisplay.FormatRecordedDate(1793836800) != "2026-11-05" || OnboardHudDisplay.FormatRecordedDate(0) != "--" || OnboardHudDisplay.FormatRecordedDate(long.MaxValue) != "--") throw new Exception("Reference recording date formatting failed.");
            report.Add("PASS reference time/date formatting and missing metadata");
            ValidateHeadsetLevel();
            report.Add("PASS gravity-aligned headset tilt, yaw independence and whole-degree formatting");
            foreach (string path in new[] { "Assets/Scenes/424 Nordschleife Scene.unity", "Assets/Scenes/424 Nordschleife Scene Tech Demo.unity", "Assets/Scenes/424 Le Mans Scene.unity" })
            {
                if (!File.Exists(path)) { report.Add("SKIP absent scene " + path); continue; }
                var scene = SceneManager.GetSceneByPath(path);
                bool alreadyLoaded = scene.isLoaded;
                if (!alreadyLoaded) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try
                {
                    var cars = scene.GetRootGameObjects().Where(g => g.transform.Find("Onboard VR Dashboard") != null).ToArray();
                    if (cars.Length != 1) throw new Exception("Expected one production HUD: " + path);
                    Check(cars[0]);
                    if (cars[0].GetComponentInChildren<OnboardHudDisplay>(true).FindTimingSource() == null) throw new Exception("HUD cannot resolve the track's lap timer: " + path);
                    report.Add("PASS " + path);
                }
                finally
                {
                    if (!alreadyLoaded) EditorSceneManager.CloseScene(scene, true);
                }
            }
            Directory.CreateDirectory("Private/Onshape/HUD-review");
            File.WriteAllLines("Private/Onshape/HUD-review/unity-validation.txt", report);
            Debug.Log("424_HUD_VALIDATION_PASS");
        }

        static void ValidateHeadsetLevel()
        {
            Quaternion[] poses = { Quaternion.identity, Quaternion.Euler(0, 137, 0), Quaternion.Euler(12, 0, 0), Quaternion.Euler(0, 0, -8), Quaternion.Euler(180, 0, 0) };
            float[] expected = { 0, 0, 12, 8, 180 };
            for (int i = 0; i < poses.Length; ++i)
                if (Mathf.Abs(OnboardHudDisplay.CalculateHeadsetTilt(poses[i]) - expected[i]) > .01f) throw new Exception("Headset tilt must measure pitch and roll against tracking-space up.");
            var combined = Quaternion.Euler(7, 0, -9);
            float tilt = OnboardHudDisplay.CalculateHeadsetTilt(combined);
            if (tilt <= 9 || Mathf.Abs(OnboardHudDisplay.CalculateHeadsetTilt(Quaternion.Euler(0, 123, 0) * combined) - tilt) > .01f) throw new Exception("Combined headset tilt must be independent of heading and recenter yaw.");
            if (OnboardHudDisplay.FormatHeadsetTilt(0) != "0" || OnboardHudDisplay.FormatHeadsetTilt(4.2f) != "4" || OnboardHudDisplay.FormatHeadsetTilt(4.8f) != "5" || OnboardHudDisplay.FormatHeadsetTilt(float.NaN) != "--" || OnboardHudDisplay.FormatHeadsetTilt(float.PositiveInfinity) != "--") throw new Exception("Headset tilt must use whole degrees or dashes when unavailable.");
        }

        public static void Check(GameObject car)
        {
            var group = car.transform.Find("Onboard VR Dashboard");
            if (group == null) throw new Exception("Missing HUD group.");
            var screen = group.Find("Onshape HUD");
            if (screen == null || group.Find("VR Dashboard") != null || Vector3.Distance(Perrinn424CadDriverPose.CarPosition(car.transform, screen), FaceCentre) > .000001f || Quaternion.Angle(screen.localRotation, FaceRotation) > .001f || screen.localScale != Vector3.one) throw new Exception("HUD position or rotation differs from Onshape.");
            var meshes = screen.GetComponentsInChildren<MeshFilter>();
            var bounds = new Bounds();
            foreach (var mesh in meshes) bounds.Encapsulate(mesh.sharedMesh.bounds);
            if (Vector3.Distance(bounds.size, new Vector3(.300f, .050f, .005f)) > .000001f) throw new Exception("HUD dimensions differ from Onshape.");
            var hud = group.GetComponentInChildren<OnboardHudDisplay>(true);
            if (hud == null || hud.headsetLevel == null || hud.headsetLevelUnit == null || hud.throttle == null || hud.brake == null || hud.batteryTemperature == null || hud.framesPerSecond == null || hud.referenceLap == null || hud.recordedDate == null || hud.idealLap == null || hud.rearView == null || hud.rearView.texture == null) throw new Exception("HUD data or camera binding is missing.");
            var details = new[] { hud.framesPerSecond, hud.referenceLap, hud.recordedDate, hud.idealLap };
            for (int i = 0; i < details.Length; ++i)
            {
                var rect = details[i].rectTransform;
                var label = details[i].transform.parent.Find(details[i].name.Replace(" Value", " Label")).GetComponent<Text>();
                string[] captions = { "FPS", "Reference", "Recorded", "Current" };
                if (label.text != captions[i] || label.alignment != TextAnchor.MiddleLeft || label.rectTransform.anchoredPosition.y != rect.anchoredPosition.y || label.rectTransform.anchoredPosition.x + label.rectTransform.sizeDelta.x >= rect.anchoredPosition.x || rect.sizeDelta.y < 48) throw new Exception("HUD details must use aligned single-line label/value rows.");
                if (details[i].alignment != TextAnchor.MiddleRight || Mathf.Abs(rect.anchoredPosition.x + rect.sizeDelta.x - 1512) > .01f || i > 0 && details[i - 1].rectTransform.anchoredPosition.y <= rect.anchoredPosition.y) throw new Exception("HUD reference column order or numeric alignment is incorrect.");
            }
            var values = new[] { hud.headsetLevel, hud.throttle, hud.brake, hud.batteryTemperature };
            if (values.Select(t => t.rectTransform.anchoredPosition.x).Distinct().Count() != 1 || values.Any(t => t.alignment != TextAnchor.MiddleRight)) throw new Exception("HUD numeric grid is misaligned.");
            for (int row = 0; row < values.Length; ++row)
                if (values[row].rectTransform.anchoredPosition.y != -(20 + row * 56) || values[row].rectTransform.sizeDelta.y != 48) throw new Exception("HUD must show head level, throttle, brake and battery temperature from top to bottom.");
            if (hud.headsetLevelUnit.text != "°" || hud.transform.Find("HEAD LEVEL Label").GetComponent<Text>().text != "HEAD LEVEL") throw new Exception("Headset level caption or degree unit is missing.");
            var display = hud.transform;
            foreach (var value in values)
            {
                string name = value.name.Replace(" Value", "");
                var label = (RectTransform)display.Find(name + " Label");
                var unit = (RectTransform)display.Find(name + " Unit");
                if (label.anchoredPosition.y != value.rectTransform.anchoredPosition.y || unit.anchoredPosition.y != value.rectTransform.anchoredPosition.y || label.anchoredPosition.x != 24 || unit.anchoredPosition.x != 372) throw new Exception("HUD label or unit grid is misaligned.");
            }
            if (hud.GetComponentsInChildren<Image>(true).Any(i => i.type == Image.Type.Filled)) throw new Exception("HUD contains a bar graph.");
            var target = group.GetComponentInChildren<Camera>(true).targetTexture;
            if (target.width != 1536 || target.height != 256) throw new Exception("HUD render target must be 6:1.");
            if (screen.Find("LCD Screen").GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_EmissionMap") != target) throw new Exception("HUD screen material is not connected to its render target.");
            var miniDash = car.GetComponentInChildren<DashboardDisplay>(true);
            if (miniDash == null || miniDash.timeDifference == null || miniDash.drsImage == null) throw new Exception("Mini dash delta or DRS was lost.");
        }
    }
}
