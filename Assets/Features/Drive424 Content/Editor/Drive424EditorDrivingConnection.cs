#if UNITY_EDITOR
using System;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Perrinn.Drive424.Editor
{
    // One menu-owned invitation/session. No diagnostic capture or official lap writer.
    [InitializeOnLoad]
    public static class Drive424EditorDrivingConnection
    {
        [Serializable] sealed class Handoff
        {
            public Drive424AppearanceData driverAppearance;
            public Drive424RecordingAccess replayAccess;
        }
        static Drive424GhostEditorBridge bridge;
        static Perrinn424CarController car;
        static Drive424LiveRuntime live;
        static Drive424LiveConnection ownedConnection;
        static Drive424AppearanceData driverAppearance;
        static Drive424EditorPairAppearance appearance;
        static Drive424RecordingAccess access;
        static string scene, accountUid, activeTrack;
        static Drive424EditorLinkStore.Credential credential;
        static Drive424EditorLinkClient direct;
        static Task<string> directPending;
        static double directStarted;
        static bool requestingDefaults, forgetting;
        static int defaultsChecks;
        static double nextDefaults, defaultsUntil;
        internal static Drive424EditorLinkClient.Transport Transport;
        [Serializable] sealed class LinkAcknowledgement { public int version; public string id, accountUid; }
        [Serializable] sealed class ForgetAcknowledgement { public bool revoked; }
        internal sealed class AutomaticConnection
        {
            public bool Pending { get; private set; }
            double until;
            public void Start(double now) { Pending = true; until = now + 10; }
            public void Cancel() { Pending = false; }
            public bool TryTake(double now, bool playing, bool ready)
            {
                if (!Pending) return false;
                if (!playing || now >= until) { Cancel(); return false; }
                if (!ready) return false;
                Cancel(); return true;
            }
        }
        static readonly AutomaticConnection automatic = new AutomaticConnection();
        static bool ownsBackground, previousBackground;
        static Drive424EditorDrivingConnection()
        {
            Drive424EditorConnection.Toggle = Toggle;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += state => {
                if (state == PlayModeStateChange.ExitingPlayMode) { Disconnect(); }
                if (state == PlayModeStateChange.EnteredPlayMode && !Application.isBatchMode && EditorPrefs.GetBool("PERRINN424.AutoConnect",true)) {
                    automatic.Start(EditorApplication.timeSinceStartup);
                }
            };
            AssemblyReloadEvents.beforeAssemblyReload += Disconnect;
        }
        [MenuItem("PERRINN 424/Simulation/Connect on Play")]
        static void ToggleAutomatic() => EditorPrefs.SetBool("PERRINN424.AutoConnect",!EditorPrefs.GetBool("PERRINN424.AutoConnect",true));
        [MenuItem("PERRINN 424/Simulation/Connect on Play",true)]
        static bool AutomaticState() {Menu.SetChecked("PERRINN 424/Simulation/Connect on Play",EditorPrefs.GetBool("PERRINN424.AutoConnect",true));return true;}
        static void Label(string value, bool failed = false)
        {
            Drive424EditorConnection.Label = value;
            Drive424EditorConnection.Failed = failed;
        }
        static void Toggle()
        {
            automatic.Cancel();
            if (bridge != null || direct != null || live != null || access != null) { Disconnect(); return; }
            Connect(Application.OpenURL);
        }
        static void Connect(Action<string> openBrowser)
        {
            try {
                car = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
                if (!EditorApplication.isPlaying || EditorApplication.isPaused || !car || !car.isActiveAndEnabled)
                    throw new InvalidOperationException();
                if (car.GetComponent<Drive424LiveRuntime>() || car.GetComponent<Drive424PairRuntime>()) {
                    car = null; Label("Session already connected", true); return;
                }
                int track = Drive424InputCloneWindow.DetectTrack(car.gameObject.scene.path);
                if (track < 0) { car = null; Label("Circuit unavailable", true); return; }
                scene = car.gameObject.scene.path;
                previousBackground = Application.runInBackground; ownsBackground = true;
                Application.runInBackground = true;
                activeTrack = Tracks[track];
                try {
                    credential = Drive424EditorLinkStore.Load();
                    if (credential == null) {
                        credential = Drive424EditorLinkStore.Create(); Drive424EditorLinkStore.Save(credential);
                    } else if (!string.IsNullOrEmpty(credential.accountUid)) { BeginDirect(); return; }
                } catch { Disconnect(); Label("Editor storage unavailable", true); return; }
                bridge = new Drive424GhostEditorBridge("https://perrinn.com", activeTrack, paired: true, replay: true, editorLink: credential.Id);
                openBrowser(bridge.Origin + "/drive-424#editorPair=" + bridge.Nonce + "&track=" + bridge.Track + "&editorLink=1");
                Label("Connecting to PERRINN… (cancel)");
            } catch { Fail(); }
        }
        static readonly string[] Tracks = { "nordschleife", "silverstone", "le-mans", "spa-francorchamps" };
        static void Tick()
        {
            if (automatic.Pending) {
                var target = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
                bool ready = !EditorApplication.isPaused && target && target.isActiveAndEnabled
                    && Drive424InputCloneWindow.DetectTrack(target.gameObject.scene.path) >= 0
                    && !target.GetComponent<Drive424LiveRuntime>() && !target.GetComponent<Drive424PairRuntime>();
                if (automatic.TryTake(EditorApplication.timeSinceStartup, EditorApplication.isPlaying, ready)) Toggle();
            }
            if (forgetting) { PollDirect(); return; }
            // Reset transfers the existing session to a replacement car. Keep the same
            // recording capability until that bounded operation finishes, then bind only
            // the car holding our exact connection in the original scene.
            if (!car && ownedConnection?.Alive == true && access?.Valid == true) {
                if (Drive424SimulationRestart.InProgress) return;
                var replacement = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
                var replacementLive = replacement ? replacement.GetComponent<Drive424LiveRuntime>() : null;
                if (replacement && replacement.gameObject.scene.path == scene && SceneManager.GetActiveScene().path == scene
                    && replacementLive && ReferenceEquals(replacementLive.Connection, ownedConnection)) {
                    try {
                        appearance?.Dispose();
                        car = replacement; live = replacementLive;
                        appearance = new Drive424EditorPairAppearance(car.gameObject, driverAppearance, accountUid);
                    } catch { Fail(); return; }
                }
            }
            if (!car) { if (bridge != null || direct != null || live != null || access != null) Disconnect(); return; }
            if (!EditorApplication.isPlaying || car.gameObject.scene.path != scene || SceneManager.GetActiveScene().path != scene) {
                Disconnect(); return;
            }
            if (access != null && !access.Valid) { Disconnect(); Label("PERRINN connection expired", true); return; }
            if (directPending != null) PollDirect();
            if (direct != null && directPending == null && live && !EditorApplication.isPaused
                && defaultsChecks < 480 && EditorApplication.timeSinceStartup < defaultsUntil
                && EditorApplication.timeSinceStartup >= nextDefaults) {
                defaultsChecks++; requestingDefaults = true;
                nextDefaults = EditorApplication.timeSinceStartup + 60;
                directStarted = Drive424PairClient.Now;
                directPending = direct.Send("{\"action\":\"defaults\"}");
            }
            if (bridge == null) return;
            if (bridge.TryTakeDefaults(out var update)) {
                bool applied=false;
                try {
                    var request=JsonUtility.FromJson<DefaultsUpdate>(Encoding.UTF8.GetString(update));
                    if(request==null || request.accountUid!=accountUid || request.defaults==null)throw new InvalidOperationException();
                    var baseline=car.GetComponent<Drive424DefaultSetup>();if(!baseline)throw new InvalidOperationException();
                    baseline.UpdateDefaults(request.defaults);applied=true;
                } catch { Label("PERRINN defaults unavailable",true); }
                finally { Array.Clear(update,0,update.Length);bridge.Complete(applied); }
            }
            if (bridge.TryTake(out var bytes)) {
                bool accepted = false;
                try {
                    if (!string.IsNullOrEmpty(bridge.EditorLink)) AcceptLink(bytes);
                    else { Accept(bytes); Label("Disconnect PERRINN"); }
                    accepted = true;
                } catch { CleanupSession(); Label("PERRINN connection failed", true); }
                finally { Array.Clear(bytes, 0, bytes.Length); bridge.Complete(accepted); }
            }
            if (bridge.Accepted && !string.IsNullOrEmpty(bridge.EditorLink)) {
                bridge.Dispose(); bridge = null; BeginDirect(); return;
            }
            if (!bridge.Waiting && !bridge.Accepted) {
                bool accepted = bridge.Accepted;
                bridge.Dispose(); bridge = null;
                if (!accepted) Fail();
            }
        }
        [Serializable] sealed class DefaultsUpdate { public string accountUid; public Drive424DefaultSetupData defaults; }
        static void Accept(byte[] bytes) => AcceptTimed(bytes, bridge?.ReceivedAt ?? Drive424PairClient.Now);
        static void AcceptTimed(byte[] bytes, double started)
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || !car || !car.isActiveAndEnabled
                || car.gameObject.scene.path != scene || SceneManager.GetActiveScene().path != scene
                || car.GetComponent<Drive424LiveRuntime>() || car.GetComponent<Drive424PairRuntime>())
                throw new InvalidOperationException();
            string json = Encoding.UTF8.GetString(bytes);
            var admission = JsonUtility.FromJson<Drive424PairAdmission>(json);
            var handoff = JsonUtility.FromJson<Handoff>(json);
            double received = started;
            admission?.AnchorTime(admission.serverTime, received);
            handoff?.replayAccess?.AnchorTime(admission?.serverTime ?? 0, received);
            if (admission == null || !admission.Valid || !admission.LiveSession || admission.trackId != (activeTrack ?? bridge?.Track)
                || handoff?.replayAccess == null || !handoff.replayAccess.Valid
                || handoff.replayAccess.accountUid != admission.accountUid || handoff.replayAccess.trackId != admission.trackId)
                throw new InvalidOperationException();
            appearance = new Drive424EditorPairAppearance(car.gameObject, handoff.driverAppearance, admission.accountUid);
            live = Drive424LiveRuntime.Attach(car, admission, handoff.driverAppearance.displayName, handoff.driverAppearance.colourId, null, repositionOnJoin: false);
            if (!live.Running) throw new InvalidOperationException();
            accountUid=admission.accountUid;
            ownedConnection = live.Connection;
            driverAppearance = handoff.driverAppearance;
            access = handoff.replayAccess;
            Drive424RecordingAccess.SetEditorAccess(access, admission.accountUid, admission.trackId);
        }
        static void AcceptLink(byte[] bytes)
        {
            var value = JsonUtility.FromJson<LinkAcknowledgement>(Encoding.UTF8.GetString(bytes));
            if (value == null || value.version != 1 || value.id != credential?.Id || value.id != bridge.EditorLink
                || value.accountUid == null || !System.Text.RegularExpressions.Regex.IsMatch(value.accountUid, "^[A-Za-z0-9_-]{1,128}$"))
                throw new InvalidOperationException();
            credential.accountUid = value.accountUid;
            Drive424EditorLinkStore.Save(credential);
        }
        static void BeginDirect()
        {
            direct = new Drive424EditorLinkClient(credential.token, Transport);
            requestingDefaults = false; defaultsChecks = 0;
            directStarted = Drive424PairClient.Now;
            directPending = direct.Send("{\"action\":\"connect\",\"requestId\":\"" + Guid.NewGuid().ToString("N")
                + "\",\"trackId\":\"" + activeTrack + "\"}");
            Label("Connecting to PERRINN… (cancel)");
        }
        static void PollDirect()
        {
            if (directPending == null || !directPending.IsCompleted) return;
            var pending = directPending; directPending = null;
            bool defaultsRequest = requestingDefaults;
            requestingDefaults = false;
            try {
                string json = pending.GetAwaiter().GetResult();
                if (forgetting) {
                    if (JsonUtility.FromJson<ForgetAcknowledgement>(json)?.revoked != true) throw new InvalidOperationException();
                    Drive424EditorLinkStore.Delete(); Disconnect(); Label("Editor forgotten"); return;
                }
                if (defaultsRequest) {
                    var value = JsonUtility.FromJson<DefaultsUpdate>(json);
                    var baseline = car ? car.GetComponent<Drive424DefaultSetup>() : null;
                    if (value == null || value.accountUid != accountUid || value.defaults == null || !baseline) throw new InvalidOperationException();
                    baseline.UpdateDefaults(value.defaults);
                    nextDefaults = EditorApplication.timeSinceStartup + 60; return;
                }
                var admission = JsonUtility.FromJson<Drive424PairAdmission>(json);
                if (admission == null || !string.IsNullOrEmpty(credential.accountUid) && admission.accountUid != credential.accountUid)
                    throw new InvalidOperationException();
                AcceptTimed(Encoding.UTF8.GetBytes(json), directStarted);
                credential.accountUid = admission.accountUid;
                Drive424EditorLinkStore.Save(credential);
                nextDefaults = EditorApplication.timeSinceStartup + 60;
                defaultsUntil = EditorApplication.timeSinceStartup + Math.Min(28800,
                    (admission.expiresAt - admission.Now) / 1000d);
                Label("Disconnect PERRINN");
            } catch (Drive424EditorLinkClient.UnlinkedException) {
                bool wasForgetting = forgetting;
                try { Drive424EditorLinkStore.Delete(); }
                catch { Disconnect(); Label("Forget editor unavailable", true); return; }
                Disconnect(); Label(wasForgetting ? "Editor forgotten" : "PERRINN link unavailable", !wasForgetting);
            } catch {
                if (forgetting) { Disconnect(); Label("Forget editor unavailable", true); }
                else if (defaultsRequest) { defaultsChecks = 480; Label("PERRINN defaults unavailable", true); }
                else Fail();
            }
        }
        [MenuItem("PERRINN 424/Simulation/Forget editor")]
        internal static void ForgetEditor()
        {
            if (forgetting) return;
            Disconnect();
            try {
                credential = Drive424EditorLinkStore.Load();
                if (credential == null) { Label("Editor forgotten"); return; }
                direct = new Drive424EditorLinkClient(credential.token, Transport); forgetting = true;
                directStarted = Drive424PairClient.Now;
                directPending = direct.Send("{\"action\":\"forget\"}");
                Label("Forgetting editor…");
            } catch { Disconnect(); Label("Forget editor unavailable", true); }
        }
        static void CleanupSession()
        {
            Drive424ReplayRuntime.CloseEditorPlayback(access);
            if (live) UnityEngine.Object.DestroyImmediate(live); live = null;
            ownedConnection?.Dispose(); ownedConnection = null;
            driverAppearance = null;
            Drive424RecordingAccess.ClearEditorAccess(access); access = null;
            appearance?.Dispose(); appearance = null;
        }
        static void Fail() { Disconnect(); Label("PERRINN connection failed", true); }
        public static void Disconnect()
        {
            automatic.Cancel();
            bridge?.Dispose(); bridge = null;
            CleanupSession();
            direct?.Dispose(); direct = null;
            if (directPending != null) directPending.ContinueWith(task => { var ignored = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            directPending = null;
            credential = null; requestingDefaults = forgetting = false;
            car = null; scene = null; accountUid = null; activeTrack = null;
            if (ownsBackground) Application.runInBackground = previousBackground;
            ownsBackground = false;
            Label("Connect to PERRINN");
        }
    }
}
#endif
