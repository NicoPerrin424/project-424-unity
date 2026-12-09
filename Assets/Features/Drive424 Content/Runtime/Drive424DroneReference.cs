using System;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Reuse the loaded circuit and the bounded traffic projection. No recording
    // load, scan per frame, Autopilot activation or mutable driving state.
    public sealed class Drive424DroneReference
    {
        readonly Func<RecordedLap> source;
        RecordedLap lap;
        Drive424TrafficTrace trace;
        public Drive424DroneReference(Func<RecordedLap> source) { this.source = source; }
        public DroneReferenceSample Sample(Vector3 target)
        {
            var next = source();
            if (next != lap) {
                lap = next;
                trace = lap && lap.samples != null && lap.Count <= 180000 ? new Drive424TrafficTrace(lap) : null;
            }
            if (!lap || trace == null || !trace.TrySample(target, out var time, out var point, out var speed)
                || float.IsNaN(speed) || float.IsInfinity(speed) || (point - target).sqrMagnitude > 144f) return default;
            return new DroneReferenceSample { Lap = lap, Time = time, Position = point, Speed = Mathf.Max(5f, speed) };
        }
    }
}
