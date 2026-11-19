#if UNITY_EDITOR
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Perrinn424.AutopilotSystem;

namespace Perrinn.Drive424
{
    // Editor-only Game-view controls; seven cached graphs, repainted at most 10 Hz.
    [DefaultExecutionOrder(10002)]
    public sealed class Drive424LiveFeedback : MonoBehaviour
    {
        public Drive424LiveRuntime Session;
        public Drive424FpsHistory History { get; } = new Drive424FpsHistory();
        const int Width = 408, Height = 1356+Editor.Drive424CloneCapturePanel.Height, GraphWidth = 330, GraphHeight = 90;
        public Drive424TrajectoryHistory TrajectoryHistory { get; } = new Drive424TrajectoryHistory();
        readonly Editor.Drive424CloneCapturePanel capturePanel=new Editor.Drive424CloneCapturePanel();
        readonly Drive424TrajectoryGraphs trajectoryGraphs = new Drive424TrajectoryGraphs();
        Drive424LiveRuntime trajectorySession;
        Autopilot trajectoryAutopilot;
        RecordedLap trajectoryLap;
        Drive424TrajectoryErrors trajectory;
        int ContentHeight => Session.Connection.IsEditorEcho?Height:Height-4*144;
        int trajectorySlot = -1;
        uint trajectoryEpoch;
        bool trajectoryPaused;
        Vector2 scroll;
        static readonly Color[] ModeColours = { new Color(.35f, .65f, 1), new Color(.8f, .55f, 1), new Color(.4f, 1, .65f) };
        readonly Color32[] pixels = new Color32[GraphWidth * GraphHeight];
        Texture2D graph, panelBackground;
        Drive424CloneCameraView cloneView;
        int cameraSlot = -1;
        const double CameraGapSeconds = 5;
        double cameraMissingSince = double.NaN;
        string cameraError = "";
        Rect panel;
        bool placed, paused, rendering = true;
        double nextPaint;
        float ceiling = 120;
        GUIStyle text, large, small, window;
        string fps = "—", average = "—", state = "";
        Drive424CloneDetailLevel trajectoryDetail;
        Drive424CloneDetailLevel HistoryMode => Session.EditorDetail(cameraSlot)?.Level??Drive424CloneDetailLevel.Hidden;
        bool Running => Session!=null && Session.Running;
        void OnEnable() { EditorApplication.pauseStateChanged += PauseChanged; }
        void OnDisable()
        {
            EditorApplication.pauseStateChanged -= PauseChanged; ReturnCamera(); ReleaseGraph();
            trajectoryGraphs.Dispose(); TrajectoryHistory.Clear();
            trajectorySession = null;trajectoryAutopilot=null;trajectoryLap=null;trajectory=null;
            if (panelBackground) DestroyImmediate(panelBackground); panelBackground = null;
            text = large = small = window = null;
        }
        void PauseChanged(PauseState value)
        {
            if (Running) History.Break(Drive424PairClient.Now, HistoryMode);
            TrajectoryHistory.Break();
        }
        void ReleaseGraph() { if (graph) DestroyImmediate(graph); graph = null; }
        void Update()
        {
            if (!Running) { ReturnCamera(); return; }
            UpdateCamera(Drive424PairClient.Now);
            bool stopped = Time.timeScale <= 0;
            if (stopped != paused || rendering != Session.EditorCloneRenderingEnabled) {
                rendering = Session.EditorCloneRenderingEnabled; paused = stopped; History.Break(Drive424PairClient.Now, HistoryMode); }
            if (!paused) History.Observe(Drive424PairClient.Now, Time.unscaledDeltaTime, HistoryMode);
        }
        void LateUpdate()
        {
            if (!Running) { TrajectoryHistory.Clear(); trajectorySession = null; return; }
            EnsureCameraSlot();
            double now = Drive424PairClient.Now;
            if(trajectorySession!=Session) {
                trajectorySession=Session;trajectoryAutopilot=Session.GetComponentInChildren<Autopilot>(true);
                trajectoryLap=null;trajectory=null;TrajectoryHistory.Clear();
            }
            bool echo=Session.Connection.IsEditorEcho;
            if(!echo) {
                var lap=trajectoryAutopilot?trajectoryAutopilot.recordedLap:null;
                if(lap!=trajectoryLap){trajectoryLap=lap;trajectory=lap?new Drive424TrajectoryErrors(lap):null;TrajectoryHistory.Clear();}
            }
            var peer = cameraSlot >= 0 ? Session.Connection?.Peer(cameraSlot) : null;
            uint epoch = peer?.ReferenceEpoch ?? 0;
            if (cameraSlot != trajectorySlot) {
                trajectorySlot = cameraSlot; trajectoryEpoch = epoch; TrajectoryHistory.Clear();
            } else if (epoch != trajectoryEpoch) {
                trajectoryEpoch = epoch; TrajectoryHistory.Break();
            }
            bool stopped = EditorApplication.isPaused || Time.timeScale <= 0;
            if (stopped != trajectoryPaused) {
                trajectoryPaused = stopped; TrajectoryHistory.Break();
            }
            if (stopped || !TrajectoryHistory.Due(now)) return;
            var unified=Session.EditorDetail(cameraSlot);
            if(unified!=null && unified.Level!=trajectoryDetail){trajectoryDetail=unified.Level;TrajectoryHistory.Break();}
            var physics=Session.EditorCloneCar(cameraSlot);
            Vector2 physicsError = new Vector2(float.NaN, float.NaN), graphicsError = physicsError;
            Vector3 physicsAngles = new Vector3(float.NaN, float.NaN, float.NaN), graphicsAngles = physicsAngles;
            float physicsLongitudinal=float.NaN,graphicsLongitudinal=float.NaN;
            if(peer?.HasFreshSnapshot==true && unified!=null && unified.Level!=Drive424CloneDetailLevel.Hidden) {
                if(echo) {
                    var referencePosition=Session.transform.position;var referenceRotation=Session.transform.rotation;
                    if(physics)Drive424TrajectoryErrors.TryMeasurePose(referencePosition,referenceRotation,
                        physics.transform.position,physics.transform.rotation,out physicsError,out physicsLongitudinal,out physicsAngles);
                    if(unified.PredictionValid)Drive424TrajectoryErrors.TryMeasurePose(referencePosition,referenceRotation,
                        unified.Prediction.position,unified.Prediction.rotation,out graphicsError,out graphicsLongitudinal,out graphicsAngles);
                } else if(trajectory!=null) {
                    // Multiplayer has no local original car: only signed lateral/vertical
                    // distance to the shared recorded root trajectory is measurable here.
                    if(physics)trajectory.TryMeasure(physics.transform.position,out physicsError);
                    if(unified.PredictionValid)trajectory.TryMeasure(unified.Prediction.position,out graphicsError);
                }
            }
            TrajectoryHistory.Add(now, physicsError, graphicsError, physicsLongitudinal, graphicsLongitudinal, physicsAngles, graphicsAngles);
        }
        public static Rect ClampPanel(Rect panel, float width, float height)
        {
            panel.x = Mathf.Clamp(panel.x, 8, Mathf.Max(8, width - panel.width - 8));
            panel.y = Mathf.Clamp(panel.y, 8, Mathf.Max(8, height - panel.height - 8));
            return panel;
        }
        void OnGUI()
        {
            if (!Running) return;
            if (text == null) {
                text = new GUIStyle(GUI.skin.label) { fontSize = 14 };
                text.normal.textColor = Color.white;
                large = new GUIStyle(text) { fontSize = 20 };
                small = new GUIStyle(text) { fontSize = 12 };
                panelBackground = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                panelBackground.SetPixel(0, 0, new Color32(18, 22, 28, 255)); panelBackground.Apply(false);
                window = new GUIStyle(GUI.skin.window) { fontSize = 13, border = new RectOffset() };
                foreach (var state in new[] { window.normal, window.hover, window.active, window.focused,
                    window.onNormal, window.onHover, window.onActive, window.onFocused }) {
                    state.background = panelBackground; state.textColor = Color.white;
                }
            }
            Matrix4x4 previousMatrix = GUI.matrix; Color previousColour = GUI.color; int previousDepth = GUI.depth;
            try {
                float scale = Mathf.Min(Mathf.Min(Mathf.Clamp(Screen.height / 900f, .8f, 1.6f),
                    Screen.width / (Width + 16f)), Screen.height / 402f);
                if (scale <= 0) return;
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1)); GUI.depth = -10000;
                float width = Screen.width / scale, height = Screen.height / scale;
                if (!placed) { panel = new Rect(width - Width - 12, 58, Width, ContentHeight); placed = true; }
                panel.height = Mathf.Min(ContentHeight, height - 16);
                panel = ClampPanel(panel, width, height);
                panel = GUI.Window(GetInstanceID(), panel, DrawPanel, Session.Connection?.IsEditorEcho == true ? "Clone comparison" : "Multiplayer", window);
                panel = ClampPanel(panel, width, height);
            } finally { GUI.matrix = previousMatrix; GUI.color = previousColour; GUI.depth = previousDepth; }
        }
        void DrawPanel(int id)
        {
            scroll = GUI.BeginScrollView(new Rect(0, 28, Width, panel.height - 28), scroll, new Rect(0, 28, 388, ContentHeight - 28));
            DrawPanelContents();
            GUI.EndScrollView();
            GUI.DragWindow(new Rect(0, 0, Width, 26));
        }
        void DrawPanelContents()
        {
            var detail=Session.EditorDetail(cameraSlot);
            var root=Session.EditorCloneCar(cameraSlot);var controls=root?root.GetComponent<Drive424PairInput>():null;
            bool testGap=Session.EditorUseTestGap && cameraSlot==Session.EditorTestSlot;
            float gap=detail==null?float.NaN:testGap?detail.TestGap:detail.GapSeconds;
            string gapText=float.IsNaN(gap)||float.IsInfinity(gap)?"Gap unavailable":
                (testGap?"Test gap ":"Gap ")+Mathf.Abs(gap).ToString("F2",CultureInfo.InvariantCulture)+" s"+(gap<0?" ahead":gap>0?" behind":" alongside");
            string level=detail==null?"Waiting for clone":detail.Level.ToString();
            if(controls!=null && controls.PhysicsRecoveryCount>0)level+=" · resets "+controls.PhysicsRecoveryCount;
            GUI.Label(new Rect(12,34,364,28),gapText+" · "+level,text);
            double now = Drive424PairClient.Now;
            DrawCameraControls(now);
            if (Event.current.type == EventType.Repaint && now >= nextPaint) {
                fps = Format(History.Fps) + " FPS"; average = Format(History.Average) + "  ·  2 s average";
                state = EditorApplication.isPaused || paused ? "Paused" : controls!=null && now-controls.LastPhysicsRecoveryAt<2?"Physics reset":History.Settling(now) ? "Settling" :
                    (detail!=null && !detail.PredictionValid) ? "Waiting for prediction" : cameraError;
                PaintGraph(now); trajectoryGraphs.Paint(TrajectoryHistory, now,Session.Connection.IsEditorEcho); nextPaint = now + .1;
            }
            GUI.Label(new Rect(12, 110, 166, 28), fps, large);
            GUI.color = new Color(1, .73f, .3f);
            GUI.Label(new Rect(184, 114, 192, 24), average, text); GUI.color = Color.white;
            var gate=controls?.Collisions;
            var previousColour=GUI.color;
            GUI.color=detail!=null && detail.Level==Drive424CloneDetailLevel.Physics && gate && gate.IsColliding
                ?new Color(.4f,1,.65f):new Color(1,.73f,.3f);
            GUI.Label(new Rect(12,144,235,22),CollisionStatus(detail?.Level,gate),small);
            GUI.color=previousColour;
            GUI.Label(new Rect(252,144,124,20),state,small);
            bool renderClone = GUI.Toggle(new Rect(12, 172, 122, 22), Session.EditorCloneRenderingEnabled,
                new GUIContent("Render clone", "Draw clone models only; positioning, physics, animation, audio and reflections continue."));
            Session.SetEditorCloneRendering(renderClone);
            GUI.Label(new Rect(150,172,226,22),"100 Hz · 100 ms",small);
            int extra=Editor.Drive424CloneCapturePanel.Height;
            capturePanel.Draw(Session,new Rect(0,204,388,extra),small);
            int offset=76+extra;
            {
                bool test=GUI.Toggle(new Rect(12,204+extra,112,22),Session.EditorUseTestGap,new GUIContent("Test gap","Override only tier selection: negative ahead, positive behind. Cars and packets are unchanged."));
                float distance=GUI.HorizontalSlider(new Rect(128,210+extra,164,20),Session.EditorTestGap,-12,12);
                GUI.Label(new Rect(300,204+extra,76,22),Drive424TrafficTrace.FormatGap(distance),small);
                float oldLabelWidth=EditorGUIUtility.labelWidth;EditorGUIUtility.labelWidth=90;
                float ahead=EditorGUI.FloatField(new Rect(12,232+extra,174,22),new GUIContent("Physics ahead"),Session.DetailSettings.PhysicsAheadSeconds);
                float behind=EditorGUI.FloatField(new Rect(202,232+extra,174,22),new GUIContent("Physics behind"),Session.DetailSettings.PhysicsBehindSeconds);
                float hideAhead=EditorGUI.FloatField(new Rect(12,260+extra,174,22),new GUIContent("Hide ahead"),Session.DetailSettings.HideAheadSeconds);
                float hideBehind=EditorGUI.FloatField(new Rect(202,260+extra,174,22),new GUIContent("Hide behind"),Session.DetailSettings.HideBehindSeconds);
                float height=EditorGUI.FloatField(new Rect(12,288+extra,174,22),new GUIContent("Reset height m"),Session.RecoverySettings.MaximumHeightError);
                float tilt=EditorGUI.FloatField(new Rect(202,288+extra,174,22),new GUIContent("Reset tilt °"),Session.RecoverySettings.MaximumTiltError);
                Session.RecoverySettings.MaximumHeightError=height;Session.RecoverySettings.MaximumTiltError=tilt;
                EditorGUIUtility.labelWidth=oldLabelWidth;
                if(test!=Session.EditorUseTestGap || Mathf.Abs(distance-Session.EditorTestGap)>.01f
                    || ahead!=Session.DetailSettings.PhysicsAheadSeconds || behind!=Session.DetailSettings.PhysicsBehindSeconds
                    || hideAhead!=Session.DetailSettings.HideAheadSeconds || hideBehind!=Session.DetailSettings.HideBehindSeconds) {
                    Session.EditorUseTestGap=test;Session.EditorTestGap=distance;Session.EditorTestSlot=cameraSlot;
                    Session.DetailSettings.PhysicsAheadSeconds=ahead;Session.DetailSettings.PhysicsBehindSeconds=behind;
                    Session.DetailSettings.HideAheadSeconds=hideAhead;Session.DetailSettings.HideBehindSeconds=hideBehind;
                    Session.GetComponent<Drive424CloneCapture>()?.MarkSettings();
                    History.Break(now,HistoryMode);TrajectoryHistory.Break();
                }
            }
            GUI.color = Color.cyan; GUI.Label(new Rect(42, 238+offset, 140, 20), "FPS", small);
            GUI.color = new Color(1, .73f, .3f); GUI.Label(new Rect(184, 238+offset, 192, 20), "2 s average", small); GUI.color = Color.white;
            if (graph) GUI.DrawTexture(new Rect(42, 262+offset, GraphWidth, GraphHeight), graph);
            GUI.Label(new Rect(8, 254+offset, 35, 20), ceiling.ToString("F0", CultureInfo.InvariantCulture), small);
            GUI.Label(new Rect(8, 338+offset, 35, 20), "0", small);
            GUI.Label(new Rect(42, 358+offset, 160, 20), "10 s · change markers", small);
            GUI.Label(new Rect(338, 358+offset, 38, 20), "Now", small);
            trajectoryGraphs.Draw(small, cameraSlot, Session.Connection.IsEditorEcho, offset, true);
        }
        // Describes contact with the local owned car. Remote/remote pairs have their own overlap gate.
        public static string CollisionStatus(Drive424CloneDetailLevel? level,Drive424PairCollisions gate)
        {
            if(!level.HasValue)return "Car contact OFF · no clone";
            if(level!=Drive424CloneDetailLevel.Physics)return "Car contact OFF · physics disabled";
            if(!gate)return "Car contact OFF · unavailable";
            if(gate.IsColliding)return "Car contact ON"+(gate.InErrorGrace?" · error grace":"");
            string reason;
            switch(gate.CurrentBlocker) {
                case Drive424PairCollisions.Blocker.Confidence: reason="settling "+Mathf.RoundToInt(gate.Confidence*100)+"%";break;
                case Drive424PairCollisions.Blocker.Overlap: reason="cars overlap";break;
                case Drive424PairCollisions.Blocker.TrackingError: reason="tracking error";break;
                case Drive424PairCollisions.Blocker.Stale: reason="stale data";break;
                case Drive424PairCollisions.Blocker.InvalidPrediction: reason="invalid prediction";break;
                case Drive424PairCollisions.Blocker.BoundsCheckPending: reason="checking clearance";break;
                case Drive424PairCollisions.Blocker.BoundsUnavailable: reason="clearance unavailable";break;
                case Drive424PairCollisions.Blocker.PositionRecovery: reason="position recovery";break;
                default: reason="settling";break;
            }
            return "Car contact OFF · "+reason;
        }
        void EnsureCameraSlot()
        {
            // Selection belongs to a peer slot, not to the current frame's render readiness.
            // Brief prediction/echo gaps must not silently select another seat or erase its plots.
            if (cameraSlot >= 0 && cameraSlot < Drive424LiveConnection.Capacity
                && Session.Connection?.Peer(cameraSlot) != null) return;
            cameraSlot = NextCameraSlot(-1);
        }
        int NextCameraSlot(int after)
        {
            for (int offset = 1; offset <= Drive424LiveConnection.Capacity; offset++) {
                int slot = (after + offset + Drive424LiveConnection.Capacity) % Drive424LiveConnection.Capacity;
                if (Session.Connection?.Peer(slot)?.HasSnapshot == true || Session.EditorCloneCar(slot)) return slot;
            }
            return -1;
        }
        void DrawCameraControls(double now)
        {
            EnsureCameraSlot();
            bool available = Session.EditorViewCar(cameraSlot);
            using (new EditorGUI.DisabledScope(!available && cloneView == null)) {
                if (GUI.Button(new Rect(12, 72, 116, 26), cloneView == null ? "View clone" : "My car")) {
                    if (cloneView != null) ReturnCamera();
                    else {
                        try {
                            cloneView = Drive424CloneCameraView.Create(Session.transform);
                            if (!cloneView.Follow(Session.EditorViewCar(cameraSlot)?.transform)) ReturnCamera();
                            cameraError = "";
                        } catch (System.Exception error) { ReturnCamera(); cameraError = "Camera unavailable"; Debug.LogWarning("Clone camera: " + error.Message); }
                    }
                    History.Break(now, HistoryMode);
                }
            }
            int next = NextCameraSlot(cameraSlot);
            using (new EditorGUI.DisabledScope(next < 0 || next == cameraSlot))
                if (GUI.Button(new Rect(136, 72, 116, 26), Session.Connection?.IsEditorEcho == true ? "Car two" : cameraSlot < 0 ? "Next car" : "Seat " + (cameraSlot + 1) + " →")) {
                    cameraSlot = next;
                    UpdateCamera(Drive424PairClient.Now);
                    History.Break(now, HistoryMode);
                }
            using (new EditorGUI.DisabledScope(cloneView == null))
                if (GUI.Button(new Rect(260, 72, 116, 26), "Next camera")) {
                    cloneView.NextMode(); History.Break(now, HistoryMode);
                }
        }
        void UpdateCamera(double now)
        {
            if (cloneView == null) return;
            if (!Running) { ReturnCamera(); return; }
            Session.SetEditorViewedClone(cameraSlot);
            var target = Session.EditorViewCar(cameraSlot);
            var detail=Session.EditorDetail(cameraSlot);
            bool followed=target && (detail?.Level==Drive424CloneDetailLevel.Hidden
                ? detail.PredictionValid && cloneView.FollowPose(target.transform,detail.Prediction.position,detail.Prediction.rotation)
                : cloneView.Follow(target.transform));
            if (followed) { cameraMissingSince = double.NaN; return; }
            // Retain the selected peer/camera through brief prediction gaps.
            // Keep the owned anchor proxy and selected seat rather than leaving clone view.
            if (double.IsNaN(cameraMissingSince)) cameraMissingSince = now;
            if (now - cameraMissingSince >= CameraGapSeconds) {
                ReturnCamera(); cameraError = "Clone unavailable";
            }
        }
        void ReturnCamera()
        {
            if(Session!=null)Session.SetEditorViewedClone(-1);
            cloneView?.Dispose(); cloneView = null; cameraMissingSince = double.NaN;
        }
        static string Format(float value) => float.IsNaN(value) || float.IsInfinity(value) ? "—" : value.ToString("F0", CultureInfo.InvariantCulture);
        void PaintGraph(double now)
        {
            if (!graph) graph = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            ceiling = 60;
            for (int i = 0; i < History.Count; i++) {
                var sample = History.At(i);
                if (now - sample.Time <= Drive424FpsHistory.GraphSeconds) ceiling = Mathf.Max(ceiling, sample.Fps);
            }
            ceiling = Mathf.Ceil(ceiling / 30) * 30;
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(25, 31, 39, 255);
            for (int row = 0; row < GraphHeight; row += (GraphHeight - 1) / 3)
                for (int x = 0; x < GraphWidth; x++) pixels[row * GraphWidth + x] = new Color32(47, 54, 65, 255);
            Drive424FpsHistory.Point previous = default; bool connected = false;
            int px = 0, py = 0, pa = 0;
            for (int i = 0; i < History.Count; i++) {
                var sample = History.At(i); double age = now - sample.Time;
                if (age < 0 || age > Drive424FpsHistory.GraphSeconds) { connected = false; continue; }
                int x = Mathf.Clamp(Mathf.RoundToInt((1 - (float)(age / Drive424FpsHistory.GraphSeconds)) * (GraphWidth - 1)), 0, GraphWidth - 1);
                int y = Y(sample.Fps), a = Y(sample.Average);
                bool join = connected && previous.Segment == sample.Segment && sample.Time - previous.Time < .35;
                if (connected && previous.Segment != sample.Segment)
                    for (int row = 0; row < GraphHeight; row++) pixels[row * GraphWidth + x] = ModeColours[(int)sample.Mode];
                if (join) Line(px, py, x, y, Color.cyan);
                else pixels[y * GraphWidth + x] = Color.cyan;
                if (!float.IsNaN(sample.Average)) {
                    if (join && !float.IsNaN(previous.Average)) Line(px, pa, x, a, new Color(1, .73f, .3f));
                    else pixels[a * GraphWidth + x] = new Color(1, .73f, .3f);
                }
                connected = true; previous = sample; px = x; py = y; pa = a;
            }
            graph.SetPixels32(pixels); graph.Apply(false);
        }
        int Y(float value) => float.IsNaN(value) ? 0 : Mathf.RoundToInt(Mathf.Clamp01(value / ceiling) * (GraphHeight - 1));
        void Line(int x, int y, int endX, int endY, Color colour)
        {
            int dx = Mathf.Abs(endX - x), dy = -Mathf.Abs(endY - y);
            int sx = x < endX ? 1 : -1, sy = y < endY ? 1 : -1, error = dx + dy;
            while (true) {
                pixels[y * GraphWidth + x] = colour;
                if (x == endX && y == endY) break;
                int twice = 2 * error;
                if (twice >= dy) { error += dy; x += sx; }
                if (twice <= dx) { error += dx; y += sy; }
            }
        }
    }
}
#endif
