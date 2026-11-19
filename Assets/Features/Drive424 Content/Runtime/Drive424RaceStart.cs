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
        readonly Drive424GridHold grid = new Drive424GridHold();
        double gridded, missed, noticeUntil;
        string notice;
        public bool CancellationVisible => Drive424PairClient.Now < noticeUntil;
        public bool Held { get; private set; }
        public Drive424RaceStart(Perrinn424CarController owner, Drive424LiveConnection live, Drive424TrafficDisplay hud)
        {
            car = owner; connection = live; display = hud;
            autopilot = owner.GetComponentInChildren<Autopilot>(true);
            timer = UnityEngine.Object.FindObjectOfType<LapTimer>();
            car.RaceGridHold = EvaluateHold;
        }
        public bool Step()
        {
            var clock = connection.Race;
            if (CancellationVisible) { display.ShowRace(notice, 0, false); return false; }
            double now = Drive424PairClient.Now;
            if (!connection.Running || (Held && !clock.Fresh(now))) { Abort(true); return false; }
            if (!clock.Fresh(now)) { display.ShowRace(null, 0, false); return false; }
            double utc = clock.Utc(now), start = clock.StartAt;
            EvaluateHold();
            if (CancellationVisible) return false;
            if (start > 0 && utc >= start - 30000 && utc < start && gridded != start && missed != start) {
                // A late/reconnected driver, slow clock handshake or delayed grid packet cannot join this start.
                if (utc > start - 29000) missed = start;
                else if (clock.Rank == 0) { /* Wait up to one second for the frozen grid roster. */ }
                else if (Drive424RaceGrid.TryPose(car, clock.Rank, out var position, out var rotation)) {
                    if (autopilot && autopilot.IsOn) autopilot.ToggleStatus();
                    timer?.InvalidateLap();
                    gridded = start;
                    grid.Place(car, position, rotation);
                    Held = true;
                } else {
                    missed = start; notice = "Start cancelled · Grid unavailable";
                    noticeUntil = now + 5; display.ShowRace(notice, 0, false); return false;
                }
            }
            if (Held && autopilot && autopilot.IsOn) autopilot.ToggleStatus();
            var phase = Drive424RacePhase.At(start, utc);
            string label = phase.Label;
            if (missed == start && utc < start && utc >= start - 30000) label += " · Next grid";
            display.ShowRace(label, phase.Reds, phase.Green, phase.Cue);
            return Held;
        }
        bool EvaluateHold()
        {
            if (!Held) return false;
            double now = Drive424PairClient.Now;
            var clock = connection.Race;
            if (!connection.Running || !clock.Fresh(now)) Abort(true);
            else if (clock.StartAt != gridded) Abort(false);
            else if (clock.Utc(now) >= gridded) { Held = false; grid.Release(); }
            return Held;
        }
        public void Abort(bool disconnected)
        {
            bool wasHeld = Held;
            Held = false; grid.Release();
            if (gridded != 0) missed = gridded;
            if (disconnected && connection.Running) connection.Dispose();
            if (wasHeld) {
                notice = disconnected ? "Start cancelled · Connection lost" : "Start cancelled";
                noticeUntil = Drive424PairClient.Now + 5;
                display.ShowRace(notice, 0, false);
            }
        }
        public void Release() { Held = false; grid.Release(); if (car) car.RaceGridHold = null; }
    }
}
