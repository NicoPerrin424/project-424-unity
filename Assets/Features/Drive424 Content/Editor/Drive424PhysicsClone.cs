#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Perrinn424.AutopilotSystem;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424.Editor
{
    public sealed class Drive424PhysicsClone : IDisposable
    {
        // Retain vehicle simulation and its visuals, never controls, replay, UI,
        // recorders or hardware integrations. Unknown scripts are removed before activation.
        static readonly HashSet<string> Allowed = new HashSet<string> {
            "Perrinn424CarController", "Perrinn424.Perrinn424Underfloor", "Perrinn424Aerodynamics",
            "Perrinn424ActivePowerBalance", "Perrinn424SpeedLimiter", "Perrinn424.Perrinn424RegenPower",
            "Perrinn424CollisionPenalty", "Perrinn424CollisionWarningLights", "Perrinn424.Battery", "Perrinn424.LeMansPitLimiter",
            "VehiclePhysics.VPKinematicWheelCollider", "VehiclePhysics.VPStandardWheelCollider",
            "VehiclePhysics.VPLegacyWheelCollider", "VehiclePhysics.VPAdvancedDamper",
            "VehiclePhysics.VPAntiRollBar", "VehiclePhysics.VPProgressiveSuspension",
            "VehiclePhysics.VPVehicleInertia", "VehiclePhysics.VPAeroSurface", "VehiclePhysics.VPRollingFriction",
            "VehiclePhysics.VPVisualEffects",
            "VehiclePhysics.VPTireFrictionModifier", "VehiclePhysics.VPTireFrictionMultiplier",
            "VehiclePhysics.VPTirePressureEmulator", "VehiclePhysics.Utility.AttachVisualElements",
            "Perrinn424.Perrinn424GenericTelemetry", "Perrinn424MguTelemetry"
        };
        Drive424CloneTvView tvView;
        public GameObject Root { get; private set; }
        public Perrinn424CarController Car { get; private set; }
        public Drive424CloneInput Input { get; private set; }
        public Drive424CloneLapProgress LapProgress { get; private set; }
        public string DisabledScripts { get; private set; }
        public static bool Keeps(Type type) => Allowed.Contains(type.FullName);
        public Drive424PhysicsClone(Perrinn424CarController source, Drive424InputClient client)
        {
            if (source == null || source.GetComponent<Rigidbody>() == null) throw new ArgumentException("Select a 424 car.");
            var autopilot = source.GetComponentInChildren<Autopilot>(true);
            if (autopilot == null || autopilot.lateralCorrector == null)
                throw new ArgumentException("Car one needs autopilot position-correction settings.");
            // Copy serialized tuning, never car one's live PID history or rigidbody.
            var corrector = JsonUtility.FromJson<PositionCorrector>(JsonUtility.ToJson(autopilot.lateralCorrector));
            Drive424ClonePidSettings.ApplyProjectDefaults(corrector);
            corrector.PlanarForceLimitsEnabled = false;
            // Instantiate into an inactive hierarchy: no cloned OnEnable, device
            // registration, recorder or hardware output can run before stripping.
            var staging = new GameObject("Input clone staging"); staging.SetActive(false);
            try {
                Root = Object.Instantiate(source.gameObject, staging.transform, true);
                Root.name = "Car 2 — London input clone";
                Root.SetActive(false);
                RemoveRuntimePhysics(Root);
                var sourceBody = source.GetComponent<Rigidbody>();
                Root.transform.SetPositionAndRotation(sourceBody.position, sourceBody.rotation);
                var disabled = new SortedSet<string>();
                foreach (var script in Root.GetComponentsInChildren<MonoBehaviour>(true)) {
                    if (script == null) continue;
                    if (Keeps(script.GetType())) continue;
                    disabled.Add(script.GetType().FullName);
                    script.enabled = false;
                }
                // Preserve only the cloned detection transform before discarding the
                // transponder: retaining it would feed the shared scene LapTimer.
                var transponder = Root.GetComponentInChildren<Transponder>(true);
                Transform detectionPoint = transponder == null ? null : transponder.detectionPoint;
                RemoveOtherScripts(Root);
                // Fresh default after stripping; source tuning/opt-out state is not shared.
                // At the project's 500 Hz reference this leaves damping unchanged.
                Root.AddComponent<Drive424DamperStepCorrection>();
                LapProgress = Root.AddComponent<Drive424CloneLapProgress>();
                LapProgress.DetectionPoint = detectionPoint;
                LapProgress.InitialDistance = source.telemetry?.latest?.distance ?? 0;
                var sourceRegen = source.GetComponentInChildren<Perrinn424.Perrinn424RegenPower>(true);
                foreach (var regen in Root.GetComponentsInChildren<Perrinn424.Perrinn424RegenPower>(true)) {
                    regen.UseIndependentLapEvents(sourceRegen != null && sourceRegen.LapStarted);
                    LapProgress.BeginLap += regen.BeginLap;
                }
                foreach (var limiter in Root.GetComponentsInChildren<Perrinn424.LeMansPitLimiter>(true)) {
                    limiter.AllowLocalInput = false; limiter.showHUD = false;
                }
                // Animate from this clone's simulated steering; never read local keys.
                foreach (var visuals in Root.GetComponentsInChildren<VPVisualEffects>(true))
                    visuals.headLightsToggleKey = VersionCompatibility.UnityKey.None;
                DisabledScripts = string.Join(", ", disabled);
                foreach (var camera in Root.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
                foreach (var listener in Root.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
                foreach (var audio in Root.GetComponentsInChildren<AudioSource>(true)) { audio.playOnAwake = false; audio.enabled = false; }
                foreach (var canvas in Root.GetComponentsInChildren<Canvas>(true)) canvas.enabled = false;
                foreach (var battery in Root.GetComponentsInChildren<Perrinn424.Battery>(true)) battery.lapTimer = null;
                Car = Root.GetComponent<Perrinn424CarController>();
                var body = Root.GetComponent<Rigidbody>(); body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero;
                Input = Root.AddComponent<Drive424CloneInput>(); Input.Client = client; Input.positionCorrector = corrector;
                foreach (var aero in Root.GetComponentsInChildren<Perrinn424Aerodynamics>(true))
                    aero.WakeAvailable = () => client != null && client.Running && client.HasSnapshot
                        && Drive424InputClient.Now - client.Latest.sentAt >= 0
                        && Drive424InputClient.Now - client.Latest.sentAt <= .25;
                Root.transform.SetParent(source.transform.parent, true);
                Root.SetActive(true);
                IgnoreCarCollisions(source.gameObject, Root);
                tvView = new Drive424CloneTvView(source.gameObject);
            } catch { Dispose(); throw; }
            finally { Object.DestroyImmediate(staging); }
        }
        static void RemoveRuntimePhysics(GameObject root)
        {
            // VPP's unsprung wheel bodies are generated actors marked DontSave.
            // Copying a live hierarchy copies these actors too; each wheel's Awake
            // would then create a second body/joint set on top of the copied one.
            foreach (var body in root.GetComponentsInChildren<Rigidbody>(true)) {
                if (body == null || body.gameObject == root) continue;
                if ((body.gameObject.hideFlags & HideFlags.DontSave) == HideFlags.DontSave)
                    Object.DestroyImmediate(body.gameObject);
            }
        }
        static void RemoveOtherScripts(GameObject root)
        {
            var remaining = new List<MonoBehaviour>();
            foreach (var script in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (script != null && !Keeps(script.GetType())) remaining.Add(script);
            // Remove RequireComponent dependants first, then their dependencies.
            while (remaining.Count > 0) {
                bool removed = false;
                for (int i = remaining.Count - 1; i >= 0; i--) {
                    var candidate = remaining[i]; bool required = false;
                    foreach (var other in root.GetComponentsInChildren<MonoBehaviour>(true)) {
                        if (other == null || other == candidate || other.gameObject != candidate.gameObject) continue;
                        foreach (RequireComponent requirement in other.GetType().GetCustomAttributes(typeof(RequireComponent), true))
                            if ((requirement.m_Type0 != null && requirement.m_Type0.IsInstanceOfType(candidate))
                                || (requirement.m_Type1 != null && requirement.m_Type1.IsInstanceOfType(candidate))
                                || (requirement.m_Type2 != null && requirement.m_Type2.IsInstanceOfType(candidate))) required = true;
                    }
                    if (required) continue;
                    Object.DestroyImmediate(candidate); remaining.RemoveAt(i); removed = true;
                }
                if (!removed) throw new InvalidOperationException("Clone contains unsupported component dependencies.");
            }
        }
        public static void IgnoreCarCollisions(GameObject main, GameObject clone)
        {
            var originals = main.GetComponentsInChildren<Collider>(true);
            var copies = clone.GetComponentsInChildren<Collider>(true);
            if (originals.Length > 128 || copies.Length > 128) throw new InvalidOperationException("Car collider budget exceeded.");
            foreach (var original in originals) foreach (var copy in copies)
                if (original != null && copy != null) Physics.IgnoreCollision(original, copy, true);
        }
        public void Dispose()
        {
            tvView?.Dispose(); tvView = null;
            if (Root != null) { Root.SetActive(false); Object.DestroyImmediate(Root); }
            Root = null; Car = null; Input = null; LapProgress = null;
        }
    }
}
#endif
