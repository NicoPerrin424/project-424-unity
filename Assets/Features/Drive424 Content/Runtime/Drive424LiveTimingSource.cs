using System;
using UnityEngine;
using VehiclePhysics.Timing;

namespace Perrinn.Drive424
{
    public sealed class Drive424LiveTimingSource : IDisposable
    {
        public Drive424LiveTiming Summary { get; } = new Drive424LiveTiming();
        LapTimer timer;
        Perrinn424CarController owner;
        bool attached;
        float start;

        public void Observe(Perrinn424CarController car)
        {
            if (!attached || owner != car) {
                Dispose(); owner = car; attached = true;
                timer = UnityEngine.Object.FindObjectOfType<LapTimer>();
                if (timer != null) {
                    timer.onBeginLap += Begin;
                    timer.onLap += Complete;
                    start = timer.currentLapStartTime;
                    Summary.Begin(false); // A lap already in progress did not start in this lease.
                }
            }
            if (timer == null || !timer.isActiveAndEnabled || !timer.hasStarted) { Summary.Unavailable(); return; }
            if (start != timer.currentLapStartTime) {
                start = timer.currentLapStartTime;
                Summary.Begin(false); // Reset/reposition without a start-line event.
            }
            Summary.Observe(Math.Max(0, timer.currentLapTime * 1000d), timer.currentLapValid);
        }

        void Begin()
        {
            start = timer.currentLapStartTime;
            Summary.Begin(true);
        }

        void Complete(float seconds, bool valid, float[] sectors, bool[] validSectors)
        {
            Summary.Complete(seconds * 1000d, valid);
        }

        public void Dispose()
        {
            if (timer != null) { timer.onBeginLap -= Begin; timer.onLap -= Complete; }
            timer = null; owner = null; attached = false;
            Summary.Unavailable();
        }
    }
}
