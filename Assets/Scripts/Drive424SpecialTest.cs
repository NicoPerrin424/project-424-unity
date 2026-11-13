using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.Timing;

namespace Perrinn424
{
    internal enum Drive424TestKind { Steering, TrackGrip }

    internal sealed class Drive424TestPlan
    {
        internal const int MaximumLaps = 12;
        internal const Drive424SteeringModel Baseline = Drive424SteeringModel.V2;
        static readonly string[] steeringLabels =
        {
            "V2 baseline", "Direct rack", "Direct rack, 6.5 MN/m", "Direct rack, 8 MN/m",
            "Direct rack, 16 MN/m", "Kinematic load transfer"
        };
        static readonly int[] steeringComparison = { 0, 1, 4, 5 };
        readonly List<int> laps = new List<int> { 0, 0, 0, 0 };

        internal Drive424TestPlan(Drive424TestKind kind) { Kind = kind; }
        internal Drive424TestKind Kind { get; }
        internal int Count => laps.Count;
        internal int OptionCount => Kind == Drive424TestKind.TrackGrip ? 9 : steeringLabels.Length;
        internal int this[int index] => laps[index];
        internal int[] Snapshot() => laps.ToArray();
        internal static string Name(Drive424TestKind kind) =>
            kind == Drive424TestKind.TrackGrip ? "Track grip" : "Steering comparison";
        internal static float GripPercent(int option) => 100f - option * 2.5f;

        internal string Label(int option) => Kind == Drive424TestKind.TrackGrip
            ? GripPercent(option).ToString("0.#", CultureInfo.CurrentCulture) + "%"
            : steeringLabels[option];

        internal void AddBaseline()
        {
            if (Count < MaximumLaps) laps.Add(0);
        }

        internal void Remove(int index)
        {
            if (Count > 1 && index >= 0 && index < Count) laps.RemoveAt(index);
        }

        internal void Set(int index, int option)
        {
            if (index >= 0 && index < Count && option >= 0 && option < OptionCount) laps[index] = option;
        }

        internal void LoadComparison()
        {
            laps.Clear();
            if (Kind == Drive424TestKind.Steering) laps.AddRange(steeringComparison);
            else for (int option = 0; option < OptionCount; option++) laps.Add(option);
        }

        internal void SetAllBaseline()
        {
            for (int i = 0; i < Count; i++) laps[i] = 0;
        }
    }

    internal sealed class Drive424SpecialTest : IDisposable
    {
        const double LapLimitSeconds = 15 * 60;
        static string notice;
        static float noticeUntil;
        internal static string Notice => Time.unscaledTime < noticeUntil ? notice : null;

        readonly Perrinn424CarController car;
        readonly LapTimer timer;
        readonly Drive424TestPlan selectedPlan;
        readonly int[] plan;
        readonly bool recordSteering;
        readonly Drive424TrackGrip trackGrip;
        Drive424SteeringLog log;
        int lap;
        double lapStart;
        bool waitingForNextStart;

        internal bool Active { get; private set; } = true;
        internal string Status { get; private set; } = "Armed · waiting for the line";
        internal Drive424SteeringModel Model => Active && lap > 0 && trackGrip == null
            ? (Drive424SteeringModel)plan[lap - 1] : Drive424TestPlan.Baseline;
        internal bool GripModified => trackGrip != null && trackGrip.Modified;

        internal Drive424SpecialTest(Perrinn424CarController car, LapTimer timer, Drive424TestPlan selectedPlan,
            bool recordSteering, Drive424TrackGrip trackGrip)
        {
            this.car = car;
            this.timer = timer;
            this.selectedPlan = selectedPlan;
            this.recordSteering = recordSteering;
            this.trackGrip = trackGrip;
            plan = selectedPlan.Snapshot();
            timer.StartLineCrossed += Crossed;
            timer.PointToPointRunFinished += FinishedPointToPointRun;
        }

        void Crossed(VehicleBase vehicle, bool completedLap)
        {
            if (vehicle != car) return;
            if (lap > 0 && !completedLap && !waitingForNextStart)
            {
                Stop("Test stopped · lap timing restarted");
                return;
            }
            if (lap == plan.Length)
            {
                Stop("Test complete · baseline restored");
                return;
            }

            waitingForNextStart = false;
            ++lap;
            lapStart = Time.fixedTimeAsDouble;
            trackGrip?.Apply(Drive424TestPlan.GripPercent(plan[lap - 1]));
            if (recordSteering && log == null) log = new Drive424SteeringLog();
            Announce($"Lap {lap} of {plan.Length} · {selectedPlan.Label(plan[lap - 1])}");
        }

        void FinishedPointToPointRun(VehicleBase vehicle, bool completedRun)
        {
            if (vehicle != car || lap == 0) return;
            if (!completedRun)
                Stop("Test stopped · run incomplete");
            else if (lap == plan.Length)
                Stop("Test complete · baseline restored");
            else
                waitingForNextStart = true;
        }

        internal void Sample(float rackLoad, float wheelCommand, bool unityFeedback)
        {
            if (!Active) return;
            if (!timer || !timer.isActiveAndEnabled || (trackGrip != null && !trackGrip.Available))
                Stop("Test stopped · timed driving unavailable");
            else if (lap == 0 || waitingForNextStart) return;
            else if (car.DirectRackFailed)
                Stop("Test stopped · rack solve failed");
            else if (log != null && log.Failed)
                Stop("Test stopped · log write failed");
            else if (Time.fixedTimeAsDouble - lapStart >= LapLimitSeconds)
                Stop("Test stopped · lap time limit reached");
            else if (car.AppliedSteeringModel == Model)
                log?.Sample(car, lap, Model, Time.fixedTimeAsDouble - lapStart, rackLoad, wheelCommand,
                    unityFeedback, trackGrip?.Percent ?? 100f);
        }

        void Announce(string message)
        {
            Status = notice = message;
            noticeUntil = Time.unscaledTime + 4f;
        }

        internal void Stop(string message)
        {
            if (!Active) return;
            End();
            Announce(message);
        }

        void End(bool shuttingDown = false)
        {
            Active = false;
            if (timer != null)
            {
                timer.StartLineCrossed -= Crossed;
                timer.PointToPointRunFinished -= FinishedPointToPointRun;
            }
            if (GripModified) trackGrip.Apply(100f);
            log?.Close(shuttingDown);
            log = null;
        }

        public void Dispose()
        {
            if (Active) End(shuttingDown: true);
            noticeUntil = 0;
        }
    }
}
