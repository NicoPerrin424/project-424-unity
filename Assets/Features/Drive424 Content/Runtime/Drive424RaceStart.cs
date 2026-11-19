using System;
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
        double gridded, missed, noticeUntil;
        string notice;
        public bool CancellationVisible => Drive424PairClient.Now < noticeUntil;
        public bool Held { get; private set; }
        public Drive424RaceStart(Perrinn424CarController owner, Drive424LiveConnection live, Drive424TrafficDisplay hud)
        {
            car = owner; connection = live; display = hud;
            autopilot = owner.GetComponentInChildren<Autopilot>(true);
            timer = UnityEngine.Object.FindObjectOfType<LapTimer>();
            car.RaceGridHold = Step;
        }
        public bool Step()
        {
            var clock = connection.Race;
            if (CancellationVisible) { display.ShowRace(notice, 0, false); return false; }
            double now = Drive424PairClient.Now;
            if (!connection.Running || (Held && !clock.Fresh(now))) { Abort(true); return false; }
            if (!clock.Fresh(now)) { display.ShowRace(null, 0, false); return false; }
            double utc = clock.Utc(now), start = clock.StartAt;
            if (Held && start != gridded) { Abort(false); return false; }
            if (Held && utc >= start) Held = false;
            if (start > 0 && utc >= start - 30000 && utc < start && gridded != start && missed != start) {
                // A late/reconnected driver, slow clock handshake or delayed grid packet cannot join this start.
                if (utc > start - 29000) missed = start;
                else if (clock.Rank == 0) { /* Wait up to one second for the frozen grid roster. */ }
                else if (Drive424RaceGrid.TryPose(car, clock.Rank, out var position, out var rotation)) {
                    if (autopilot && autopilot.IsOn) autopilot.ToggleStatus();
                    timer?.InvalidateLap();
                    car.Reposition(position, rotation);
                    var body = car.GetComponent<Rigidbody>();
                    body.velocity = body.angularVelocity = Vector3.zero;
                    gridded = start; Held = true;
                } else {
                    missed = start; notice = "Start cancelled · Grid unavailable";
                    noticeUntil = now + 5; display.ShowRace(notice, 0, false); return false;
                }
            }
            if (Held && autopilot && autopilot.IsOn) autopilot.ToggleStatus();
            int seconds = (int)Math.Ceiling((start - utc) / 1000);
            bool green = start > 0 && seconds <= 0 && seconds > -5;
            string label = start <= 0 || seconds > 60 || seconds <= -5 ? null
                : green ? "Go" : seconds > 30 ? "Grid in " + (seconds - 30) + " s"
                : missed == start ? "Start in " + seconds + " s · Next grid" : "Start in " + seconds + " s";
            display.ShowRace(label, seconds > 0 && seconds <= 5 ? 6 - seconds : 0, green);
            return Held;
        }
        public void Abort(bool disconnected)
        {
            bool wasHeld = Held;
            Held = false;
            if (gridded != 0) missed = gridded;
            if (disconnected && connection.Running) connection.Dispose();
            if (wasHeld) {
                notice = disconnected ? "Start cancelled · Connection lost" : "Start cancelled";
                noticeUntil = Drive424PairClient.Now + 5;
                display.ShowRace(notice, 0, false);
            }
        }
        public void Release() { Held = false; if (car) car.RaceGridHold = null; }
    }
}
