using Perrinn424.AutopilotSystem;
using UnityEngine;
using VehiclePhysics.Timing;

namespace Perrinn.Drive424
{
    // Called both by presentation and immediately before the car processes physics inputs.
    public sealed class Drive424RaceStart
    {
        readonly Perrinn424CarController car;
        readonly Drive424LiveConnection connection;
        readonly Drive424TrafficDisplay display;
        readonly Autopilot autopilot;
        readonly LapTimer timer;
        readonly Drive424GridTransition transition;
        readonly Perrinn424CollisionPenalty penalty;
        readonly Rigidbody body;
        Vector3 gridPosition;
        bool pedalsReleased;
        double pending;
        int pendingRank;
        double gridded, missed, noticeUntil;
        string notice;
        public bool CancellationVisible => Drive424PairClient.Now < noticeUntil;
        public bool Held { get; private set; }
        public bool GridActive => Held || pending != 0;
        public Drive424RaceStart(Perrinn424CarController owner, Drive424LiveConnection live, Drive424TrafficDisplay hud)
        {
            car = owner; connection = live; display = hud;
            transition = new Drive424GridTransition(owner.transform);
            penalty = owner.GetComponent<Perrinn424CollisionPenalty>();
            body = owner.GetComponent<Rigidbody>();
            autopilot = owner.GetComponentInChildren<Autopilot>(true);
            timer = UnityEngine.Object.FindObjectOfType<LapTimer>();
            car.RaceGridHold = EvaluateHold;
        }
        public bool Step()
        {
            var clock = connection.Race;
            if (CancellationVisible) { display.ShowRace(notice, 0, false); return false; }
            double now = Drive424PairClient.Now;
            bool readyToPlace = transition.Step(now, Time.frameCount);
            if (!connection.Running || ((Held || pending != 0) && !clock.Fresh(now))) { Abort(true); return false; }
            if (!clock.Fresh(now)) { display.ShowRace(null, 0, false); return false; }
            double utc = clock.Utc(now), start = clock.StartAt, scheduled = clock.ScheduledAt;
            EvaluateHold();
            if (CancellationVisible) return false;
            if (start > 0 && utc >= scheduled - 30000 && utc < start && gridded != start && missed != start) {
                // Keep the clock/authority checks while allowing free places until five seconds before green.
                if (utc > scheduled - 5000) missed = start;
                else if (clock.Rank == 0) { /* Await a place until the same late-join cutoff. */ }
                else {
                    pending = start; pendingRank = clock.Rank;
                    gridded = start; // Reserve this start once, including during the fade.
                    transition.Begin(now);
                }
            }
            if (readyToPlace && pending != 0) {
                if (Drive424RaceGrid.TryPose(car, pendingRank, out var position, out var rotation)) {
                    if (autopilot && autopilot.IsOn) autopilot.ToggleStatus();
                    timer?.InvalidateLap();
                    transition.Place(car, position, rotation, now);
                    pedalsReleased = false;
                    penalty?.ClearFalseStart();
                    pending = 0; Held = true;
                } else {
                    Abort(false); notice = "Start cancelled · Grid unavailable";
                    noticeUntil = now + 5; display.ShowRace(notice, 0, false); return false;
                }
            }
            if (Held && autopilot && autopilot.IsOn) autopilot.ToggleStatus();
            var phase = Drive424RacePhase.At(start, utc, clock.FinalRedAt, clock.FirstRedAt);
            string label = phase.Label;
            if (missed == start && utc < start && utc >= scheduled - 30000) label += " · Next grid";
            display.ShowRace(label, phase.Reds, phase.Green, phase.Cue, phase.LightsVisible);
            return Held;
        }
        bool EvaluateHold()
        {
            if (!Held && pending == 0) return false;
            double now = Drive424PairClient.Now;
            var clock = connection.Race;
            if (!connection.Running || !clock.Fresh(now)) Abort(true);
            else if (clock.StartAt != gridded) Abort(false);
            else if (clock.Utc(now) >= gridded) {
                if (pending != 0) Abort(false); // Never finish a delayed placement after green.
                else {
                    // Use the actual green instant even if the first frame after it arrives late.
                    penalty?.UpdateFalseStart(false, true, Time.time - (float)((clock.Utc(now) - gridded) / 1000));
                    Held = false; transition.ReleaseAtGreen();
                }
            }
            double finalRed = clock.FinalRedAt > 0 ? clock.FinalRedAt : gridded - 1000;
            // Keep the original pin/pedal hold until the fifth red, then permit a false start.
            if (Held && !transition.Active && clock.Utc(now) >= finalRed) {
                if (!pedalsReleased) {
                    transition.ReleaseHold();
                    car.ArmRaceStartPedals();
                    gridPosition = body.position;
                    pedalsReleased = true;
                }
                var movement = body.position - gridPosition;
                movement.y = 0;
                // Ignore suspension settling and centimetre-scale solver noise; count either direction.
                penalty?.UpdateFalseStart(movement.sqrMagnitude > .05f * .05f, false, Time.time);
            }
            return Held && !pedalsReleased;
        }
        public void Abort(bool disconnected)
        {
            bool wasHeld = Held || pending != 0;
            pending = 0; transition.Cancel();
            Held = false;
            penalty?.CancelFalseStart();
            if (gridded != 0) missed = gridded;
            // Grid cancellation must not terminate the recoverable driving connection.
            if (wasHeld) {
                notice = disconnected ? "Start cancelled · Connection lost" : "Start cancelled";
                noticeUntil = Drive424PairClient.Now + 5;
                display.ShowRace(notice, 0, false);
            }
        }
        public void Release()
        {
            pending = 0; transition.Dispose();
            Held = false; if (car) car.RaceGridHold = null;
            penalty?.CancelFalseStart();
        }
    }
}
