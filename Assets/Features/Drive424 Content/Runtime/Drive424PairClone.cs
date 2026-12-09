using System;
using System.Collections.Generic;
using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Perrinn424;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424
{
    public sealed class Drive424PairClone : IDisposable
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
            "Perrinn424.Perrinn424GenericTelemetry", "Perrinn424MguTelemetry",
            "Perrinn424.MGUAudioUpdater", "VehiclePhysics.VPTireAudio"
        };
        Drive424BodyContact bodyContact;
        public GameObject Root { get; private set; }
        public Perrinn424CarController Car { get; private set; }
        public Drive424PairInput Input { get; private set; }
        public Drive424PairLapProgress LapProgress { get; private set; }
        public Drive424CloneDetail Detail { get; private set; }
        public string DisabledScripts { get; private set; }
        public static bool Keeps(Type type) => Allowed.Contains(type.FullName);
        public Drive424PairClone(Perrinn424CarController source, Drive424PairClient client, bool physicsAllowed = true, bool replaySlipControl = false)
        {
            if (source == null || source.GetComponent<Rigidbody>() == null) throw new ArgumentException("Select a 424 car.");
            if (source.GetComponentsInChildren<Collider>(true).Length > 128) throw new ArgumentException("Car collider budget exceeded.");
            // Instantiate into an inactive hierarchy: no cloned OnEnable, device
            // registration, recorder or hardware output can run before stripping.
            var staging = new GameObject("Input clone staging"); staging.SetActive(false);
            try {
                Root = Object.Instantiate(source.gameObject, staging.transform, true);
                // Restore neutral before the new VPVisualEffects captures its own
                // baseline. Never alter the driving car or its animated transform.
                var sourceVisuals = source.GetComponentsInChildren<VPVisualEffects>(true);
                var cloneVisuals = Root.GetComponentsInChildren<VPVisualEffects>(true);
                for (int i = 0; i < sourceVisuals.Length; i++)
                    if (sourceVisuals[i].steeringWheel && cloneVisuals[i].steeringWheel)
                        cloneVisuals[i].steeringWheel.localRotation =
                            source.SteeringWheelNeutralRotation(sourceVisuals[i].steeringWheel);
                Perrinn424.CameraSystem.PhysicsCameraMode.RestoreCloneVisuals(source.gameObject, Root);
                Root.name = "Remote car — paired driving";
                Root.SetActive(false);
                RemoveRuntimePhysics(Root);
                // One tread query on every shared clone, including replay bots and
                // Editor echoes. Configure before activation; never retune the source car.
                foreach (var wheel in Root.GetComponentsInChildren<VPKinematicWheelCollider>(true))
                    wheel.wheelProperties.contactQueries = 1;
                // A live source car may already contain generated DSP children.
                // Recreate these from the clone's own MGU state after activation.
                foreach (var voice in Root.GetComponentsInChildren<MguMotorVoice>(true))
                    Object.DestroyImmediate(voice.gameObject);
                var sourceBody = source.GetComponent<Rigidbody>();
                Root.transform.SetPositionAndRotation(client.Latest.position, client.Latest.rotation);
                // The owned cockpit list must never become a second screen-space HUD on the clone.
                var trafficHud = Root.transform.Find("Relative traffic");
                if (trafficHud != null) Object.DestroyImmediate(trafficHud.gameObject);
                var lettering = Root.transform.Find("Driver names");
                if (lettering != null) Object.DestroyImmediate(lettering.gameObject);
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
                LapProgress = Root.AddComponent<Drive424PairLapProgress>();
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
                HideCockpitDisplayMeshes(Root);
                foreach (var battery in Root.GetComponentsInChildren<Perrinn424.Battery>(true)) battery.lapTimer = null;
                Car = Root.GetComponent<Perrinn424CarController>();
                // The clone moves after physics and may pause/resume at any render tick.
                // Query contacts from its current pose at the next physics step instead
                // of retaining VPP's asynchronous post-physics batch across that boundary.
                Car.asyncPhysicsQueries = false;
                var body = Root.GetComponent<Rigidbody>();
                // Retained car actors use dynamic physics. Do not inherit the local
                // grid hold on the chassis or other authored rigid bodies.
                foreach (var actor in Root.GetComponentsInChildren<Rigidbody>(true)) actor.isKinematic = false;
                body.position = client.Latest.position; body.rotation = client.Latest.rotation;
                body.velocity = client.Latest.velocity; body.angularVelocity = client.Latest.angularVelocity;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                Input = Root.AddComponent<Drive424PairInput>(); Input.Client = client; Input.Owner = source;
                foreach (var aero in Root.GetComponentsInChildren<Perrinn424Aerodynamics>(true))
                    aero.WakeAvailable = () => Input != null && Input.Fresh;
                var motors = Root.GetComponentsInChildren<MGUAudioUpdater>(true);
                var tires = Root.GetComponentsInChildren<VPTireAudio>(true);
                Root.AddComponent<Drive424PairAudio>().Initialize(motors, tires, Input);
                Root.transform.SetParent(source.transform.parent, true);
                if (replaySlipControl)
                    Root.AddComponent<Perrinn424.SpeedEstimatorSystem.KFSpeedEstimator>().ConfigureForReplay();
                Root.SetActive(true);
                // Give every owned actor the received rigid motion at creation, as on LOD resume.
                foreach(var actor in Root.GetComponentsInChildren<Rigidbody>(true))if(!actor.isKinematic) {
                    actor.velocity=client.Latest.velocity+Vector3.Cross(client.Latest.angularVelocity,actor.worldCenterOfMass-client.Latest.position);
                    actor.angularVelocity=client.Latest.angularVelocity;
                }
                Root.AddComponent<Drive424PairCollisions>().Configure(source, Car, Input, client.Latest.replayBot);
                var ownedHull = source.GetComponent<Perrinn424CollisionPenalty>()?.bodyCollider;
                var cloneHull = Car.GetComponent<Perrinn424CollisionPenalty>()?.bodyCollider;
                if (ownedHull && cloneHull) bodyContact = new Drive424BodyContact(ownedHull, cloneHull);
                Detail = new Drive424CloneDetail(Car, Input);
                Detail.SetPhysicsAllowed(physicsAllowed);
                // Only this car pair is gated; track collisions and project layers are unchanged.
            } catch { Dispose(); throw; }
            finally { Object.DestroyImmediate(staging); }
        }
        static void HideCockpitDisplayMeshes(GameObject root)
        {
            // These authored display meshes remain after the onboard display scripts and cameras are disabled.
            foreach (var part in root.GetComponentsInChildren<Transform>(true)) {
                if (part.name != "Onshape HUD" && part.name != "424 Mini Dashboard") continue;
                foreach (var renderer in part.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
            }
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
        static readonly Collider[] SpawnHits = new Collider[129];
        public static bool ClearSpawn(Perrinn424CarController source, Vector3 position, Quaternion rotation, bool movingOwner)
        {
            // A conservative chassis footprint above tyre-contact height, plus ground support.
            Vector3 centre = position + rotation * new Vector3(0, .65f, 0);
            int count = Physics.OverlapBoxNonAlloc(centre, new Vector3(1.2f, .35f, 3), SpawnHits, rotation, ~0, QueryTriggerInteraction.Ignore);
            if (count >= SpawnHits.Length) return false;
            for (int i = 0; i < count; i++) {
                var hit = SpawnHits[i]; SpawnHits[i] = null;
                if (movingOwner && hit.GetComponentInParent<Perrinn424CarController>() == source) continue;
                return false;
            }
            return Physics.Raycast(position + Vector3.up * 3, Vector3.down, out var ground, 10, ~0, QueryTriggerInteraction.Ignore)
                && Vector3.Dot(ground.normal, Vector3.up) > .5f;
        }
        public void Dispose()
        {
            bodyContact?.Dispose(); bodyContact = null;
            Detail?.Dispose(); Detail = null;
            if (Root != null) { Root.SetActive(false); Object.DestroyImmediate(Root); }
            Root = null; Car = null; Input = null; LapProgress = null;
        }
    }
}
