using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn424;
using Perrinn424.EditorTools;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public class Perrinn424MiniDashTests
{
    const string DashPath = "Assets/Features/Onboard Displays/Mini Dash Display.prefab";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void RenderRacePresentationWhenEvidenceIsRequested()
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_MINI_DASH_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        WithDash(original => {
            original.enabled = false;
            var copy = Object.Instantiate(original.gameObject);
            var dash = copy.GetComponent<DashboardDisplay>();
            foreach (var child in copy.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 31;
            var canvas = dash.GetComponentInChildren<Canvas>();
            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler) scaler.enabled = false;
            canvas.renderMode = RenderMode.WorldSpace;
            var canvasRect = (RectTransform)canvas.transform;
            canvasRect.sizeDelta = new Vector2(1256, 554);
            canvasRect.position = Vector3.zero;
            canvasRect.rotation = Quaternion.identity;
            canvasRect.localScale = Vector3.one;
            var panel = (RectTransform)dash.transform.Find("Canvas/Display");
            panel.localScale = Vector3.one;
            var cameraObject = new GameObject("Dash evidence camera", typeof(Camera));
            var camera = cameraObject.GetComponent<Camera>();
            camera.cullingMask = 1 << 31;
            camera.transform.position = new Vector3(0, 0, -1000);
            camera.orthographic = true; camera.orthographicSize = 277;
            camera.nearClipPlane = .1f; camera.farClipPlane = 2000;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(8, 24, 40, 255);
            canvas.worldCamera = camera;
            try {
                foreach (int width in new[] { 1440, 390 }) {
                    int height = Mathf.RoundToInt(width * 554f / 1256);
                    var target = new RenderTexture(width, height, 24);
                    var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                    camera.targetTexture = target;
                    try {
                        foreach (string state in new[] { "before", "driving", "grid", "waiting", "start", "go", "next-grid", "cancelled", "low-speed-before", "low-speed-after", "at-50", "offset-before", "offset-after", "offset-gain", "line-before", "line-after" }) {
                            dash.ShowRace(state == "driving" ? "Grid in 6 s" : state == "grid" ? "Grid in 5 s"
                                : state == "waiting" ? "Lights in 5 s" : state == "go" ? "Go"
                                : state == "next-grid" ? "Lights in 20 s · Next grid" : "Start", state == "grid" || state == "start" ? 5 : 0, state == "go", state == "waiting" || state == "next-grid");
                            if (state == "cancelled") { dash.ShowRace("Start", 5, false); dash.ShowRace("Start cancelled · Connection lost", 0, false); }
                            if (state == "before") {
                                dash.ShowRaceLights(3, false);
                                for (int i = 0; i < 5; i++) {
                                    dash.raceLights[i].rectTransform.anchoredPosition = new Vector2(100 + i * 240, -16);
                                    dash.raceLights[i].rectTransform.sizeDelta = new Vector2(96, 96);
                                }
                            } else {
                                for (int i = 0; i < 5; i++) {
                                    dash.raceLights[i].rectTransform.anchoredPosition = new Vector2(680 + i * 116, -20);
                                    dash.raceLights[i].rectTransform.sizeDelta = new Vector2(88, 88);
                                }
                            }
                            if (state == "low-speed-before" || state == "low-speed-after" || state == "at-50") {
                                dash.ShowRace(null, 0, false);
                                dash.speedMps.text = state == "at-50" ? (50f / 3.6f).ToString("0") : "0";
                                dash.gear.text = "N";
                                if (state == "low-speed-before") Invoke(dash, "UpdateDelta", (float?)12.34f);
                                else typeof(DashboardDisplay).GetMethod("UpdateDrivingDelta", Private)
                                    .Invoke(dash, new object[] { 12.34f, state == "at-50" ? 50f / 3.6f : 0f });
                            }
                            if (state.StartsWith("offset-", StringComparison.Ordinal)) {
                                dash.ShowRace(null, 0, false);
                                dash.speedMps.text = "20";
                                dash.gear.text = "D";
                                if (state == "offset-before") Invoke(dash, "UpdateDelta", (float?)-42.4f);
                                else {
                                    var update = typeof(DashboardDisplay).GetMethod("UpdateDrivingDelta", Private);
                                    update.Invoke(dash, new object[] { -121f, 0f });
                                    update.Invoke(dash, new object[] { -120f, 20f });
                                    if (state == "offset-gain") update.Invoke(dash, new object[] { -120.25f, 20f });
                                }
                            }
                            if (state.StartsWith("line-", StringComparison.Ordinal)) {
                                dash.ShowRace(null, 0, false);
                                dash.speedMps.text = "20";
                                dash.gear.text = "D";
                                if (state == "line-before") Invoke(dash, "UpdateDelta", (float?)42.4f);
                                else {
                                    typeof(DashboardDisplay).GetMethod("BeginLap", Private).Invoke(dash, null);
                                    typeof(DashboardDisplay).GetMethod("UpdateDrivingDelta", Private).Invoke(dash, new object[] { .25f, 20f });
                                }
                            }
                            Canvas.ForceUpdateCanvases(); camera.Render();
                            var previous = RenderTexture.active;
                            RenderTexture.active = target;
                            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
                            RenderTexture.active = previous;
                            File.WriteAllBytes(Path.Combine(output, state + "-" + width + ".png"), pixels.EncodeToPNG());
                        }
                    } finally { camera.targetTexture = null; target.Release(); Object.DestroyImmediate(target); Object.DestroyImmediate(pixels); }
                }
            } finally { Object.DestroyImmediate(cameraObject); Object.DestroyImmediate(copy); }
        });
    }

    [Test]
    public void RaceMessagesStartWithTheGridWarningStayOnOneLineAndNeverMoveTheLights()
    {
        WithDash(dash => {
            dash.ShowRace("Grid in 6 s", 0, false);
            Assert.That(dash.raceMessage, Is.Not.Null, "Published car bundles gain the new label at runtime.");
            Assert.That(dash.raceMessage.enabled, Is.False);
            Assert.That(dash.drivingIndicators.activeSelf, Is.True);
            var positions = dash.raceLights.Select(light => light.rectTransform.anchoredPosition).ToArray();
            for (int i = 0; i < 5; i++) {
                Assert.That(positions[i], Is.EqualTo(new Vector2(680 + 116 * i, -20)));
                Assert.That(dash.raceLights[i].rectTransform.sizeDelta, Is.EqualTo(new Vector2(88, 88)));
            }
            foreach (var message in new[] { "Grid in 5 s", "Lights in 30 s", "Lights in 5 s", "Start", "Go",
                "Lights in 20 s · Next grid", "Start cancelled · Grid unavailable", "Start cancelled · Connection lost", "Start cancelled" }) {
                dash.ShowRace("Start", 5, false);
                bool cancelled = message.StartsWith("Start cancelled");
                dash.ShowRace(message, 0, message == "Go", !cancelled);
                Assert.That(dash.raceMessage.enabled, Is.True);
                Assert.That(dash.drivingIndicators.activeSelf, Is.False);
                Assert.That(dash.raceLights.Select(light => light.rectTransform.anchoredPosition), Is.EqualTo(positions));
                var generator = new TextGenerator();
                Assert.That(generator.Populate(dash.raceMessage.text, dash.raceMessage.GetGenerationSettings(dash.raceMessage.rectTransform.rect.size)), Is.True);
                Assert.That(generator.lineCount, Is.EqualTo(1));
                float textWidth = generator.GetPreferredWidth(dash.raceMessage.text, dash.raceMessage.GetGenerationSettings(Vector2.zero)) / dash.raceMessage.pixelsPerUnit;
                Assert.That(textWidth, Is.LessThanOrEqualTo(620));
            }
            dash.ShowRace("Lights in 20 s · Next grid", 0, false, true);
            Assert.That(dash.raceMessage.text, Is.EqualTo("Next grid"));
            dash.ShowRace(null, 0, false);
            Assert.That(dash.raceMessage.enabled, Is.False);
            Assert.That(dash.raceLights.All(light => !light.enabled), Is.True);
            Assert.That(dash.drivingIndicators.activeSelf, Is.True);
            dash.ShowRace("Next race in 4 min", 0, false);
            Assert.That(dash.raceMessage.enabled, Is.False);
        });
    }

    [Test]
    public void RaceLightsReplaceTheIndicatorStripWithoutMovingSpeedGearOrPenaltyReadouts()
    {
        WithDash(dash => {
            Assert.That(dash.raceLights.Length, Is.EqualTo(5));
            var positions = dash.raceLights.Select(light => light.rectTransform.anchoredPosition).ToArray();
            foreach (int reds in new[] { 0, 1, 2, 3, 4, 5 })
            {
                dash.ShowRaceLights(reds, false);
                Assert.That(dash.drivingIndicators.activeSelf, Is.EqualTo(reds == 0));
                for (int i = 0; i < 5; i++)
                {
                    Assert.That(dash.raceLights[i].enabled, Is.EqualTo(reds > 0));
                    Assert.That(dash.raceLights[i].color, Is.EqualTo(i < reds
                        ? (Color)new Color32(255, 64, 80, 255) : (Color)new Color32(52, 69, 82, 255)));
                    Assert.That(dash.raceLights[i].rectTransform.anchoredPosition, Is.EqualTo(positions[i]));
                    Assert.That(dash.raceLights[i].raycastTarget, Is.False);
                    Assert.That(dash.raceLights[i].sprite, Is.Not.Null);
                }
            }
            dash.ShowRaceLights(0, true);
            Assert.That(dash.raceLights.All(light => light.enabled && light.color == (Color)new Color32(16, 220, 80, 255)), Is.True);
            foreach (bool penalty in new[] { true, false })
            {
                Invoke(dash, "ShowCollision", penalty);
                Assert.That(dash.raceLights.All(light => light.isActiveAndEnabled), Is.True);
                Assert.That(dash.speedMps.isActiveAndEnabled && dash.gear.isActiveAndEnabled, Is.True);
                Assert.That(dash.drivingIndicators.activeSelf, Is.False);
                Assert.That(dash.collisionDisplay.activeSelf, Is.EqualTo(penalty));
                Assert.That(dash.normalDisplay.activeSelf, Is.EqualTo(!penalty));
            }
            dash.ShowRaceLights(0, false);
            Assert.That(dash.raceLights.All(light => !light.enabled), Is.True);
            Assert.That(dash.drivingIndicators.activeSelf, Is.True);
        });
    }

    [TestCase(0)]
    [TestCase(200)]
    [TestCase(3000)]
    public void BothCountdownsKeepUnlitGridLampsAndClearOneSecondAfterGreen(int randomHoldMilliseconds)
    {
        WithDash(dash => {
            const double scheduled = 100000;
            double start = scheduled + randomHoldMilliseconds;
            double finalRed = randomHoldMilliseconds > 0 ? scheduled : 0;
            void At(double utc)
            {
                var phase = Perrinn.Drive424.Drive424RacePhase.At(start, utc, finalRed);
                dash.ShowRaceLights(phase.Reds, phase.Green, phase.LightsVisible);
            }
            At(scheduled - 35001);
            Assert.That(dash.raceLights.All(light => !light.enabled), Is.True, "Normal driving keeps its indicator strip before the grid warning.");
            for (int seconds = 5; seconds >= 1; seconds--)
            {
                At(scheduled - 30000 - seconds * 1000);
                Assert.That(dash.raceLights.All(light => light.enabled), Is.True, "The grid countdown is visible while driving.");
                Assert.That(dash.raceLights.Count(light => light.color.r > light.color.g), Is.EqualTo(seconds));
            }
            foreach (double utc in new[] { scheduled - 30000, scheduled - 15000, scheduled - 6000 })
            {
                At(utc);
                Assert.That(dash.raceLights.All(light => light.enabled && light.color == (Color)new Color32(52, 69, 82, 255)), Is.True,
                    "The five unlit lamps remain visible while waiting on the grid.");
            }
            At(scheduled - 1000);
            Assert.That(dash.raceLights.All(light => light.enabled), Is.True);
            Assert.That(dash.raceLights.Any(light => light.color.r > light.color.g), Is.True);
            At(start);
            Assert.That(dash.raceLights.All(light => light.enabled && light.color.g > light.color.r), Is.True);
            Assert.That(dash.drivingIndicators.activeSelf, Is.False);
            At(start + 999);
            Assert.That(dash.raceLights.All(light => light.enabled && light.color.g > light.color.r), Is.True);
            At(start + 1000);
            Assert.That(dash.raceLights.All(light => !light.enabled), Is.True);
            Assert.That(dash.drivingIndicators.activeSelf, Is.True);
        });
    }

    [TestCase(-2f, 0f, .5f)]
    [TestCase(-.24f, .38f, .5f)]
    [TestCase(0f, .5f, .5f)]
    [TestCase(.18f, .5f, .59f)]
    [TestCase(2f, .5f, 1f)]
    public void DeltaBarGrowsFromZeroAndSaturatesWithoutMovingItsTrack(float seconds, float min, float max)
    {
        WithDash(dash => {
            var track = dash.deltaBar.transform.parent as RectTransform;
            var position = track.anchoredPosition;
            Invoke(dash, "UpdateDelta", (float?)seconds);
            Assert.That(dash.deltaBar.rectTransform.anchorMin.x, Is.EqualTo(min).Within(.0001));
            Assert.That(dash.deltaBar.rectTransform.anchorMax.x, Is.EqualTo(max).Within(.0001));
            Assert.That(dash.deltaBar.enabled, Is.EqualTo(seconds != 0));
            Assert.That(dash.deltaZeroMarker.enabled, Is.True);
            Assert.That(track.anchoredPosition, Is.EqualTo(position));
            Assert.That(dash.deltaBar.rectTransform.offsetMin, Is.EqualTo(Vector2.zero));
            Assert.That(dash.deltaBar.rectTransform.offsetMax, Is.EqualTo(Vector2.zero));
            if (seconds < 0) Assert.That(dash.timeDifference.color.g, Is.GreaterThan(dash.timeDifference.color.r));
            if (seconds > 0) Assert.That(dash.timeDifference.color.r, Is.GreaterThan(dash.timeDifference.color.g));
        });
    }

    [Test]
    public void ReferenceDeltaIsAvailableBeforeAnyStartLineCrossing()
    {
        WithDash(dash => {
            var source = new GameObject("Startup delta reference");
            source.SetActive(false);
            var lap = ScriptableObject.CreateInstance<Perrinn424.AutopilotSystem.RecordedLap>();
            try
            {
                lap.samples = new System.Collections.Generic.List<Perrinn424.AutopilotSystem.Sample> {
                    new Perrinn424.AutopilotSystem.Sample(), new Perrinn424.AutopilotSystem.Sample()
                };
                var autopilot = source.AddComponent<Perrinn424.AutopilotSystem.Autopilot>();
                autopilot.recordedLap = lap;
                typeof(Perrinn424.AutopilotSystem.Autopilot).GetField("deltaTime", Private).SetValue(autopilot, -120f);
                typeof(DashboardDisplay).GetField("m_autopilot", Private).SetValue(dash, autopilot);
                Invoke(dash, "UpdateReferenceDelta", 20f);
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"), "The first comparison starts at zero without a start-line event.");
                typeof(Perrinn424.AutopilotSystem.Autopilot).GetField("deltaTime", Private).SetValue(autopilot, -119.75f);
                Invoke(dash, "UpdateReferenceDelta", 20f);
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.25"));
                lap.timestamp = 1;
                Invoke(dash, "UpdateReferenceDelta", 20f);
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"), "Changing reference starts a fresh comparison.");
                Invoke(dash, "UpdateReferenceDelta", 0f);
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"));
                autopilot.recordedLap = null;
                Invoke(dash, "UpdateReferenceDelta", 20f);
                Assert.That(dash.timeDifference.text, Is.EqualTo("--.--"), "A missing reference stays unavailable.");
            }
            finally { Object.DestroyImmediate(source); Object.DestroyImmediate(lap); }
        });
    }

    [Test]
    public void StartLineEventClearsOnlyTheAddedOffsetAndRestoresTheOriginalLapComparison()
    {
        WithDash(dash => {
            var carRoot = PrefabUtility.LoadPrefabContents("Assets/424 Setups/PERRINN 424 base.prefab");
            var timerRoot = new GameObject("Start line delta test");
            var timer = timerRoot.AddComponent<VehiclePhysics.Timing.LapTimer>();
            try
            {
                var car = carRoot.GetComponent<Perrinn424CarController>();
                typeof(VehiclePhysics.VehicleBehaviour).GetProperty("vehicle").SetValue(dash, car);
                dash.OnEnableVehicle();
                Assert.That(timer.onBeginLap.GetInvocationList().Any(handler => handler.Target == dash), Is.True);
                var update = typeof(DashboardDisplay).GetMethod("UpdateDrivingDelta", Private);
                update.Invoke(dash, new object[] { -120f, 20f });
                update.Invoke(dash, new object[] { -119.75f, 20f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.25"));
                timer.onBeginLap.Invoke();
                update.Invoke(dash, new object[] { .25f, 20f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.25"), "The startup offset must not survive the lap-clock reset.");
                timer.onBeginLap.Invoke();
                update.Invoke(dash, new object[] { -.25f, 20f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("-0.25"), "Later laps keep their original signed comparison.");
                update.Invoke(dash, new object[] { 30f, 0f });
                update.Invoke(dash, new object[] { 31f, 20f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"), "The low-speed reset remains available during a lap.");
                timer.onBeginLap.Invoke();
                update.Invoke(dash, new object[] { .5f, 20f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.50"));
                dash.OnDisableVehicle();
                Assert.That(timer.onBeginLap == null || !timer.onBeginLap.GetInvocationList().Any(handler => handler.Target == dash), Is.True);
            }
            finally
            {
                dash.OnDisableVehicle();
                PrefabUtility.UnloadPrefabContents(carRoot);
                Object.DestroyImmediate(timerRoot);
            }
        });
    }

    [TestCase(0f)]
    [TestCase(49.99f)]
    [TestCase(-49.99f)]
    public void LowSpeedResetsTheBaselineAndComparisonRestartsAtFifty(float kph)
    {
        WithDash(dash => {
            var update = typeof(DashboardDisplay).GetMethod("UpdateDrivingDelta", Private);
            foreach (float delta in new[] { 1f, 12.34f, 42.4f, -.24f })
            {
                update.Invoke(dash, new object[] { delta, kph / 3.6f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"));
                Assert.That(dash.deltaBar.enabled, Is.False);
                Assert.That(dash.deltaZeroMarker.enabled, Is.True);
                Assert.That(dash.timeDifference.color, Is.EqualTo((Color)new Color32(244, 246, 248, 255)));
            }
            foreach (float movingKph in new[] { 50f, 50.01f, 100f, -50f })
            {
                update.Invoke(dash, new object[] { 12.34f, movingKph / 3.6f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"));
                Assert.That(dash.deltaBar.enabled, Is.False);
                update.Invoke(dash, new object[] { 12.59f, movingKph / 3.6f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.25"));
                Assert.That(dash.deltaBar.enabled, Is.True);
                update.Invoke(dash, new object[] { 11.84f, movingKph / 3.6f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("-0.50"));
            }
            update.Invoke(dash, new object[] { 30f, 0f });
            Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"), "Slowing down again resets the baseline.");
            update.Invoke(dash, new object[] { 31f, 20f });
            Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"));
            update.Invoke(dash, new object[] { 31.25f, 20f });
            Assert.That(dash.timeDifference.text, Is.EqualTo("+0.25"));
        });
    }

    [TestCase(-120f)]
    [TestCase(120f)]
    public void BaselineUsesUnclampedDeltaAndOnlyTheRelativeResultIsCapped(float baseline)
    {
        WithDash(dash => {
            var update = typeof(DashboardDisplay).GetMethod("UpdateDrivingDelta", Private);
            update.Invoke(dash, new object[] { baseline, 20f });
            Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"));
            update.Invoke(dash, new object[] { baseline + .25f, 20f });
            Assert.That(dash.timeDifference.text, Is.EqualTo("+0.25"));
            update.Invoke(dash, new object[] { baseline - .25f, 20f });
            Assert.That(dash.timeDifference.text, Is.EqualTo("-0.25"));
            update.Invoke(dash, new object[] { baseline + 100f, 20f });
            Assert.That(dash.timeDifference.text, Is.EqualTo("+42.40"));
            update.Invoke(dash, new object[] { baseline - 100f, 20f });
            Assert.That(dash.timeDifference.text, Is.EqualTo("-42.40"));
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                update.Invoke(dash, new object[] { invalid, 0f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("--.--"));
                Assert.That(dash.deltaBar.enabled, Is.False);
                update.Invoke(dash, new object[] { baseline + 10f, 20f });
                Assert.That(dash.timeDifference.text, Is.EqualTo("+0.00"), "Recovery starts with a fresh baseline.");
            }
        });
    }

    [Test]
    public void MissingReferenceClearsThePreviousDeltaAndItsBar()
    {
        WithDash(dash => {
            Invoke(dash, "UpdateDelta", (float?)-.24f);
            foreach (float? value in new float?[] { null, float.NaN, float.PositiveInfinity })
            {
                Invoke(dash, "UpdateDelta", value);
                Assert.That(dash.timeDifference.text, Is.EqualTo("--.--"));
                Assert.That(dash.deltaBar.enabled, Is.False);
                Assert.That(dash.deltaZeroMarker.enabled, Is.False);
            }
        });
    }

    [Test]
    public void BothStatesShareBarAndCaptionGeometryWhileDividersAndDrivingReadoutsStayFixed()
    {
        WithDash(dash => {
            var panel = dash.transform.Find("Canvas/Display") as RectTransform;
            Assert.That(panel.localScale.y, Is.EqualTo(Perrinn424MiniDashSetup.LcdUvHeight));
            Assert.That(panel.localScale.x, Is.EqualTo(1));
            Assert.That(dash.transform.localScale, Is.EqualTo(Vector3.one));
            var deltaTrack = dash.deltaBar.transform.parent as RectTransform;
            var penaltyTrack = dash.collisionBar.transform.parent as RectTransform;
            Assert.That(deltaTrack.rect.size, Is.EqualTo(penaltyTrack.rect.size));
            Assert.That(deltaTrack.rect.height, Is.EqualTo(dash.frontPowerCutImage.rectTransform.rect.height));
            Assert.That(deltaTrack.rect.height, Is.EqualTo(dash.drsImage.rectTransform.rect.height));
            var seconds = dash.collisionDisplay.transform.Find("Seconds").GetComponent<Text>();
            Assert.That(seconds.fontSize, Is.GreaterThanOrEqualTo(dash.collisionCountdown.fontSize * .45f));
            Assert.That(Vector3.Distance(deltaTrack.position, penaltyTrack.position), Is.LessThan(.001f));
            var deltaLabel = dash.normalDisplay.transform.Find("Delta caption").GetComponent<Text>();
            var penaltyLabel = dash.collisionDisplay.transform.Find("Collision").GetComponent<Text>();
            Assert.That(deltaLabel.fontSize, Is.EqualTo(34));
            Assert.That(penaltyLabel.fontSize, Is.EqualTo(deltaLabel.fontSize));
            Assert.That(deltaLabel.font, Is.EqualTo(penaltyLabel.font));
            Assert.That(deltaLabel.fontStyle, Is.EqualTo(penaltyLabel.fontStyle));
            Assert.That(deltaLabel.color, Is.EqualTo(penaltyLabel.color));
            Assert.That(Vector3.Distance(deltaLabel.transform.position, penaltyLabel.transform.position), Is.LessThan(.001f));
            var persistent = new[] { panel.Find("Left divider"), panel.Find("Right divider"),
                dash.speedMps.transform, dash.gear.transform, dash.drivingIndicators.transform.Find("Front slip label"),
                dash.drivingIndicators.transform.Find("Rear slip label") };
            var before = persistent.Select(t => t.position).ToArray();
            foreach (bool penalty in new[] { true, false, true, false })
            {
                Invoke(dash, "ShowCollision", penalty);
                for (int i = 0; i < persistent.Length; i++)
                {
                    Assert.That(persistent[i].gameObject.activeInHierarchy, Is.True);
                    Assert.That(persistent[i].position, Is.EqualTo(before[i]));
                }
            }
        });
    }

    [TestCase(-42.4f)]
    [TestCase(42.4f)]
    [TestCase(-.24f)]
    [TestCase(.18f)]
    public void RenderedDeltaGlyphsKeepClearOfBothFixedDividers(float seconds)
    {
        WithDash(dash => {
            Invoke(dash, "UpdateDelta", (float?)seconds);
            var panel = dash.transform.Find("Canvas/Display") as RectTransform;
            float left = panel.InverseTransformPoint(panel.Find("Left divider").position).x;
            float right = panel.InverseTransformPoint(panel.Find("Right divider").position).x;
            var text = dash.timeDifference;
            var generator = text.cachedTextGenerator;
            generator.Populate(text.text, text.GetGenerationSettings(text.rectTransform.rect.size));
            var vertices = generator.verts;
            Assert.That(vertices.Count, Is.GreaterThan(4));
            for (int i = 0; i < vertices.Count - 4; i++)
            {
                var point = panel.InverseTransformPoint(text.transform.TransformPoint(vertices[i].position / text.pixelsPerUnit));
                Assert.That(point.x, Is.GreaterThanOrEqualTo(left + 20), "Leave clearance beside the left divider.");
                Assert.That(point.x, Is.LessThanOrEqualTo(right - 20), "Leave clearance beside the right divider.");
            }
        });
    }

    [Test]
    public void AuthoringIsRepeatableAndKeepsTheSharedPhysicalScreen()
    {
        Perrinn424MiniDashSetup.ConfigureMiniDash();
        Perrinn424MiniDashSetup.ConfigureMiniDash();
        WithDash(dash => {
            Assert.That(dash.GetComponentsInChildren<Text>(true).Count(t => t.name == "Front slip label"), Is.EqualTo(1));
            Assert.That(dash.GetComponentsInChildren<Image>(true).Count(t => t.name == "Left divider"), Is.EqualTo(1));
            Assert.That(dash.collisionCountdown, Is.Not.Null);
            Assert.That(dash.normalDisplay.activeSelf, Is.True);
            Assert.That(dash.collisionDisplay.activeSelf, Is.False);
            Assert.That(dash.raceLights.Length, Is.EqualTo(5));
            Assert.That(dash.raceLights.All(light => light && !light.enabled), Is.True);
        });
    }

    static void WithDash(Action<DashboardDisplay> action)
    {
        var root = PrefabUtility.LoadPrefabContents(DashPath);
        try
        {
            var canvas = root.GetComponentInChildren<Canvas>();
            canvas.transform.localScale = Vector3.one;
            Canvas.ForceUpdateCanvases();
            action(root.GetComponent<DashboardDisplay>());
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static void Invoke(DashboardDisplay dash, string method, object value)
    {
        typeof(DashboardDisplay).GetMethod(method, Private).Invoke(dash, new[] { value });
    }

}
