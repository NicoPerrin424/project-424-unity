using System.Collections;
using Perrinn.Drive424;
using UnityEngine;
using VehiclePhysics.Timing;

namespace Perrinn424
{
    [DisallowMultipleComponent]
    public sealed class GoodwoodRun : MonoBehaviour
    {
        const float StopSpeed = .25f;
        const float StopAngularSpeed = .25f;
        const float StopDuration = .25f;

        public Perrinn424CarController car;
        public LapTimer timer;
        public Transform staging;
        public Transform[] gates;
        public float[] gateWidths;

        Transponder transponder;
        AutopilotSystem.Autopilot reference;
        float startCrossingTime;
        Rigidbody body;
        Vector3 previous;
        bool hasPrevious;
        bool returning;
        const double CountdownSeconds = 15;
        Drive424GridTransition transition;
        Drive424TrafficDisplay traffic;
        bool ownsTraffic;
        double greenAt;
        System.Func<bool> previousHold;
        System.Func<bool> startHold;

        void Awake()
        {
            transponder = car.GetComponent<Transponder>();
            reference = car.GetComponentInChildren<AutopilotSystem.Autopilot>(true);
            body = car.GetComponent<Rigidbody>();
        }

        void OnEnable()
        {
            transition = new Drive424GridTransition(car.transform);
            if (!traffic) {
                traffic = car.GetComponent<Drive424TrafficDisplay>();
                ownsTraffic = !traffic;
                if (ownsTraffic) {
                    traffic = car.gameObject.AddComponent<Drive424TrafficDisplay>();
                    traffic.Initialize(car.transform);
                }
            }
            if (ownsTraffic) traffic.enabled = true;
            previousHold = car.RaceGridHold;
            startHold = HoldForStart;
            car.RaceGridHold = startHold;
        }

        IEnumerator Start()
        {
            returning = true;
            car.SetStandingStartTransition(true);
            bool sharedReveal = Drive424SimulationRestart.InProgress;
            if (!sharedReveal) transition.Cover();
            yield return new WaitForFixedUpdate();
            // Keep the first grid as well as later returns behind a covered frame.
            yield return null;
            transition.Place(car, staging.position, staging.rotation, Drive424PairClient.Now);
            yield return RevealAndCountDown(sharedReveal);
        }

        void Update()
        {
            if (greenAt <= 0) return;
            HoldForStart();
            var phase = Drive424RacePhase.At(greenAt * 1000, Time.timeAsDouble * 1000);
            traffic.ShowRace(phase.Label, phase.Reds, phase.Green, phase.Cue);
            if (phase.Label == null) greenAt = 0;
        }

        bool HoldForStart()
        {
            if (transition.Held && greenAt > 0 && Time.timeAsDouble >= greenAt) {
                transition.ReleaseHold();
                car.SetStandingStartTransition(false);
                hasPrevious = false;
                returning = false;
            }
            if (transition.Held && reference && reference.IsOn) reference.ToggleStatus();
            return transition.Held || previousHold?.Invoke() == true;
        }

        void OnDisable()
        {
            StopAllCoroutines();
            transition?.Dispose(); transition = null;
            if (car) {
                car.SetStandingStartTransition(false);
                if (car.RaceGridHold == startHold) car.RaceGridHold = previousHold;
            }
            greenAt = 0; returning = false; hasPrevious = false;
            if (traffic) {
                traffic.ShowRace(null, 0, false);
                if (ownsTraffic) traffic.enabled = false;
            }
        }

        void OnDestroy()
        {
            if (ownsTraffic && traffic) Destroy(traffic);
        }

        void FixedUpdate()
        {
            if (returning) return;
            transponder.GetPointAndVelocity(out var point, out _);
            if (hasPrevious)
            {
                // Check the segment actually travelled by the transponder this physics step.
                for (int i = 0; i < gates.Length; i++)
                {
                    if (!Crosses(gates[i], gateWidths[i], previous, point, out float fraction)) continue;
                    float time = Time.fixedTime - Time.fixedDeltaTime * (1f - fraction);
                    if (i == 0 && !timer.hasStarted)
                    {
                        timer.BeginPointToPointRun(car, time, Vector3.Distance(Vector3.Lerp(previous, point, fraction), point));
                        if (timer.hasStarted)
                        {
                            startCrossingTime = time;
                            reference?.BeginTimingBenchmark();
                        }
                    }
                    else if (i == gates.Length - 1 && timer.hasStarted)
                    {
                        reference?.FinishPointToPointRun(time - startCrossingTime);
                        timer.FinishPointToPointRun(car, time);
                        StartCoroutine(ReturnToStart());
                    }
                    else if (i > 0 && i < gates.Length - 1 && timer.hasStarted)
                        timer.OnTimerHit(car, i, time, 0f);
                    break;
                }
            }
            previous = point;
            hasPrevious = true;
        }

        public static bool Crosses(Transform gate, float width, Vector3 previous, Vector3 point, out float fraction)
        {
            Vector3 from = gate.InverseTransformPoint(previous);
            Vector3 to = gate.InverseTransformPoint(point);
            fraction = 0;
            if (from.z >= 0f || to.z < 0f) return false;
            fraction = -from.z / (to.z - from.z);
            Vector3 crossing = Vector3.Lerp(from, to, fraction);
            return Mathf.Abs(crossing.x) <= width * .5f && Mathf.Abs(crossing.y) <= 2f;
        }

        IEnumerator ReturnToStart()
        {
            returning = true; greenAt = 0;
            traffic.ShowRace(null, 0, false);
            var physicsStep = new WaitForFixedUpdate();
            float stoppedFor = 0f;
            while (stoppedFor < StopDuration)
            {
                yield return physicsStep;
                bool stopped = body.velocity.sqrMagnitude <= StopSpeed * StopSpeed
                    && body.angularVelocity.sqrMagnitude <= StopAngularSpeed * StopAngularSpeed;
                stoppedFor = stopped ? stoppedFor + Time.fixedDeltaTime : 0f;
            }

            car.SetStandingStartTransition(true);
            transition.Begin(Drive424PairClient.Now);
            while (!transition.Step(Drive424PairClient.Now, Time.frameCount)) yield return null;
            transition.Place(car, staging.position, staging.rotation, Drive424PairClient.Now);
            reference?.ResetAfterReturnToStart();
            yield return RevealAndCountDown(false);
        }

        IEnumerator RevealAndCountDown(bool sharedReveal)
        {
            if (!sharedReveal) {
                while (transition.Active) {
                    transition.Step(Drive424PairClient.Now, Time.frameCount);
                    yield return null;
                }
            }
            while (Drive424SimulationRestart.InProgress) yield return null;
            // Solo starts pause with driving; multiplayer starts retain their server deadline.
            greenAt = Time.timeAsDouble + CountdownSeconds;
        }
    }
}
