using UnityEngine;

namespace Perrinn.Drive424
{
    // Resolved once per local car; sampled only by the existing 20 Hz send.
    public sealed class Drive424LiveVisualState
    {
        Perrinn424CarController owner;
        Perrinn424CollisionWarningLights lights;
        Perrinn424Aerodynamics aero;
        public void Capture(Perrinn424CarController car, double simulationTime, ref Drive424PairProtocol.State state)
        {
            if (owner != car) {
                owner = car;
                lights = car ? car.GetComponent<Perrinn424CollisionWarningLights>() : null;
                aero = car ? car.GetComponentInChildren<Perrinn424Aerodynamics>(true) : null;
            }
            state.rearLightMode = Drive424PairProtocol.RearLightMode.Unknown;
            state.rearLightPhase = 0; state.hasDrsAngle = false; state.drsAngle = 0;
            if (lights) {
                lights.CaptureVisualState(simulationTime, out bool flashing, out bool steady, out float phase);
                state.rearLightMode = flashing ? Drive424PairProtocol.RearLightMode.Flashing
                    : steady ? Drive424PairProtocol.RearLightMode.Steady : Drive424PairProtocol.RearLightMode.Off;
                state.rearLightPhase = phase;
            }
            if (aero && aero.drsFlap) {
                state.hasDrsAngle = true;
                state.drsAngle = Mathf.DeltaAngle(0, aero.drsFlap.localEulerAngles.x);
            }
        }
    }
}
