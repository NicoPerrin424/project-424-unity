using System.Collections;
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
        float fade;
        Texture2D black;

        void Awake()
        {
            transponder = car.GetComponent<Transponder>();
            reference = car.GetComponentInChildren<AutopilotSystem.Autopilot>(true);
            body = car.GetComponent<Rigidbody>();
            black = Texture2D.blackTexture;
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
            returning = true;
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
            yield return FadeTo(1f, .5f);
            car.Reposition(staging.position, staging.rotation);
            reference?.ResetAfterReturnToStart();
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            yield return physicsStep;
            yield return new WaitForSeconds(.12f);
            yield return FadeTo(0f, .6f);
            hasPrevious = false;
            returning = false;
            car.SetStandingStartTransition(false);
        }

        IEnumerator FadeTo(float target, float duration)
        {
            float start = fade;
            for (float elapsed = 0; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                fade = Mathf.SmoothStep(start, target, elapsed / duration);
                yield return null;
            }
            fade = target;
        }

        void OnGUI()
        {
            if (fade <= 0f || Event.current.type != EventType.Repaint) return;
            int depth = GUI.depth;
            Color color = GUI.color;
            GUI.depth = -10000;
            GUI.color = new Color(1f, 1f, 1f, fade);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), black);
            GUI.color = color;
            GUI.depth = depth;
        }
    }
}
