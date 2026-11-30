using System;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn424
{
    // Per-car maps and cached delegates; no asset writes or allocation in the physics/solver loop.
    internal sealed class Perrinn424PenaltyPower
    {
        public bool Active { get; set; }
        public MguTorqueProvider Front { get; }
        public MguTorqueProvider Rear { get; }

        public Perrinn424PenaltyPower(DualMguTorqueMapBase source)
        {
            if (!(source is DualMguTorqueMap normal))
                throw new ArgumentException("Penalty power requires the 424 dual-MGU torque map.", nameof(source));
            var settings = JsonUtility.FromJson<DualMguTorqueMap.Settings>(JsonUtility.ToJson(normal.settings));
            settings.packPowerMax = Mathf.Min(settings.packPowerMax, Perrinn424CollisionPenalty.PowerLimitKw);
            settings.unrestrictedPowerFront *= Perrinn424CollisionPenalty.TorqueLimitFraction;
            settings.unrestrictedPowerRear *= Perrinn424CollisionPenalty.TorqueLimitFraction;
            var limited = new DualMguTorqueMap { settings = settings };
            Front = Wrap(source.TorqueProviderFront(), limited.TorqueProviderFront());
            Rear = Wrap(source.TorqueProviderRear(), limited.TorqueProviderRear());
        }

        MguTorqueProvider Wrap(MguTorqueProvider normal, MguTorqueProvider limited)
        {
            return new MguTorqueProvider {
                MaxRpm = normal.MaxRpm, MguTorqueRange = normal.MguTorqueRange,
                Inertia = normal.Inertia, Efficiency = normal.Efficiency,
                InternalFriction = normal.InternalFriction, HydraulicTorque = normal.HydraulicTorque,
                MguTorque = (rpm, efficiency, throttle, brake, limiter, balanceOffset, regenGain) => {
                    var baseline = normal.MguTorque(rpm, efficiency, throttle, brake, limiter, balanceOffset, regenGain);
                    if (!Active || baseline.Item2 <= 0f) return baseline;
                    var restricted = limited.MguTorque(rpm, efficiency, throttle, brake, limiter, balanceOffset, regenGain);
                    // A lower drive envelope must not turn positive demand into regenerative braking.
                    return restricted.Item2 >= 0f ? restricted
                        : (0f, 0f, baseline.Item3, baseline.Item4);
                }
            };
        }
    }
}
