using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    /// <summary>
    /// Experimental 250 Hz damping compensation relative to the 500 Hz reference.
    /// Enabled by default on physics clones; a no-op at the 500 Hz reference.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("PERRINN/Drive 424/Experimental Damper Step Correction")]
    public sealed class Drive424DamperStepCorrection : VehicleBehaviour
    {
        public const float ReferenceStep = .002f;
        public const float CorrectedStep = .004f;

        [Tooltip("Experimental. Validated at 250 Hz / 4 VPP substeps within a limited envelope. Leaves damping unchanged at the 500 Hz reference.")]
        public bool enableCorrection = true;

        public int UnsupportedEvaluations { get; private set; }
        bool warned;

        // VPAdvancedDamper (-100) must select the nonlinear coefficient first.
        public override int GetUpdateOrder() => 100;

        public override void OnEnableVehicle()
        {
            UnsupportedEvaluations = 0;
            warned = false;
        }

        public override void UpdateVehicleSuspension()
        {
            if (!enableCorrection || Time.fixedDeltaTime <= ReferenceStep + .0000001f
                || vehicle == null || vehicle.wheelState == null) return;
            foreach (var state in vehicle.wheelState) {
                var wheel = state.wheelCol as VPKinematicWheelCollider;
                float adjusted;
                if (wheel != null && TryGetCoefficient(state.suspensionState.damperRate,
                    wheel.unsprungMass, Time.fixedDeltaTime, out adjusted)) {
                    state.suspensionState.damperRate = adjusted;
                    continue;
                }
                if (UnsupportedEvaluations < int.MaxValue) UnsupportedEvaluations++;
                if (warned) continue;
                warned = true;
                Debug.LogWarning("Experimental damper correction: unsupported wheel, timestep or coefficient/mass ratio. "
                    + "Original damping is retained for that evaluation; the 500 Hz reference remains available.", this);
            }
        }

        /// <summary>
        /// Match two reference explicit damping decays for an isolated mass with
        /// a constant coefficient. The scalar-domain check is not a guarantee of
        /// vehicle stability or fidelity on rough surfaces. Never modifies tuning assets.
        /// Unsupported inputs return false and preserve the original coefficient.
        /// </summary>
        public static bool TryGetCoefficient(float damping, float mass, float step, out float adjusted)
        {
            adjusted = damping;
            if (!Finite(damping) || !Finite(mass) || !Finite(step)
                || damping < 0 || mass <= 0 || step <= 0) return false;
            if (step <= ReferenceStep + .0000001f) return true;
            if (Mathf.Abs(step - CorrectedStep) > .0000001f) return false;

            float ratio = damping * ReferenceStep / mass;
            if (ratio >= 2) return false;
            float decay = 1 - ratio;
            float value = mass / step * (1 - decay * decay);
            if (!Finite(value) || value < 0) return false;
            adjusted = value;
            return true;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
