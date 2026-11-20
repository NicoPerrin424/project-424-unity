using UnityEngine;
using UnityEngine.Serialization;
using VehiclePhysics;
using VehiclePhysics.Timing;

namespace Perrinn424.AutopilotSystem
{
    public class Autopilot : BaseAutopilot
    {

        [Header("References")]
        public RecordedLap recordedLap;

        [SerializeField]
        private LapTimer timer;

        [SerializeField]
        private PathDrawer pathDrawer;

        [Header("Setup")]

        [SerializeField]
        private bool autoStart = false;

        [SerializeField]
        private bool pointToPoint;

        [SerializeField]
        private AutopilotStartup startup;

        [FormerlySerializedAs("positionCorrector")]
        public PositionCorrector lateralCorrector;

        [SerializeField]
        private TimeCorrector timeCorrector;

        [FormerlySerializedAs("offset")]
        public float positionOffset = 0.9f;

        private AutopilotSearcher autopilotSearcher;
        private AutopilotDebugDrawer debugDrawer;
        private IPIDInfo PIDInfo => lateralCorrector;

        public Sample ReferenceSample { get; private set; }
        public float ReferenceSpeed { get; private set; }
        public override float PlayingTime => playingTime;
        private float playingTime;

        public override float DeltaTime => deltaTime;
        private float deltaTime;
        private Transponder benchmarkTransponder;
        private int benchmarkSegment;
        private float? benchmarkFinish;
        private RecordedLap ControlLap => IsTimingBenchmark ? recordedLap.controlRecording : recordedLap;
        private bool IsTimingBenchmark => HasReference && recordedLap.timingBenchmark;

        public override bool HasReference => recordedLap != null && recordedLap.samples != null && recordedLap.Count >= 2;
        public override float Duration => HasReference ? recordedLap.lapTime : 0;
        public override long Timestamp => HasReference ? recordedLap.timestamp : 0;
        public void SelectReference(RecordedLap lap)
        {
            if (IsOn) SetStatus(false);
            recordedLap = lap;
            benchmarkFinish = null; benchmarkSegment = 0;
            benchmarkTransponder = GetComponentInParent<Transponder>();
            autopilotSearcher = HasReference && ControlLap != null ? new AutopilotSearcher(ControlLap, pointToPoint) : null;
            pathDrawer.recordedLap = lap;
            playingTime = 0; deltaTime = float.NaN;
        }

        public override void OnEnableVehicle()
        {
            benchmarkTransponder = GetComponentInParent<Transponder>();
            autopilotSearcher = HasReference && ControlLap != null ? new AutopilotSearcher(ControlLap, pointToPoint) : null;
            lateralCorrector.Init(vehicle.cachedRigidbody);
            timeCorrector.Init(vehicle.cachedRigidbody);
            startup.Init(vehicle);
            debugDrawer = new AutopilotDebugDrawer();
            pathDrawer.recordedLap = recordedLap;

            vehicle.onBeforeUpdateBlocks += UpdateAutopilot;
            UpdateAutopilot();

            if (autoStart)
            {
                SetStatus(true);
            }
        }

        public override void OnDisableVehicle()
        {
            vehicle.onBeforeUpdateBlocks -= UpdateAutopilot;
        }

        public void UpdateAutopilot()
        {
            RefreshAvailability();
            if (IsTimingBenchmark)
            {
                UpdateTimingBenchmark();
                if (IsOn && autopilotSearcher != null)
                {
                    autopilotSearcher.Search(vehicle.transform);
                    ReferenceSample = GetInterpolatedNearestSample();
                    UpdateAutopilotInOnStatus();
                }
                return;
            }
            if (!HasReference || autopilotSearcher == null) { deltaTime = float.NaN; return; }
            autopilotSearcher.Search(vehicle.transform);
            ReferenceSample = GetInterpolatedNearestSample();
            ReferenceSpeed = ReferenceSample.speed;
            playingTime = CalculatePlayingTime();
            deltaTime = timer.currentLapTime - PlayingTime;
            pathDrawer.index = autopilotSearcher.StartIndex;

            if (IsOn)
            {
                UpdateAutopilotInOnStatus();
            }
        }

        public void ResetAfterReturnToStart()
        {
            if (IsOn) SetStatus(false);
            autopilotSearcher = HasReference && ControlLap != null ? new AutopilotSearcher(ControlLap, pointToPoint) : null;
            startup.isStartUp = true;
            pathDrawer.index = 0;
            benchmarkSegment = 0;
            playingTime = 0;
            deltaTime = benchmarkFinish ?? float.NaN;
        }

        public void BeginTimingBenchmark()
        {
            if (!IsTimingBenchmark) return;
            benchmarkFinish = null; benchmarkSegment = 0;
            playingTime = 0; deltaTime = 0;
        }

        public void FinishPointToPointRun(float elapsed)
        {
            if (IsOn) SetStatus(false);
            if (!IsTimingBenchmark) return;
            playingTime = recordedLap.lapTime;
            benchmarkFinish = elapsed - playingTime;
            deltaTime = benchmarkFinish.Value;
        }

        private void UpdateTimingBenchmark()
        {
            if (benchmarkFinish.HasValue) { deltaTime = benchmarkFinish.Value; return; }
            if (!timer.hasStarted || benchmarkTransponder == null) { deltaTime = float.NaN; return; }
            benchmarkTransponder.GetPointAndVelocity(out var point, out _);
            int first = Mathf.Max(0, benchmarkSegment - 25);
            int last = Mathf.Min(recordedLap.Count - 2, benchmarkSegment + 50);
            float nearest = float.PositiveInfinity, ratio = 0;
            for (int i = first; i <= last; i++)
            {
                Vector3 start = recordedLap[i].position, segment = recordedLap[i + 1].position - start;
                float length = segment.sqrMagnitude;
                if (length <= .000001f) continue;
                float fraction = Mathf.Clamp01(Vector3.Dot(point - start, segment) / length);
                float distance = (point - (start + fraction * segment)).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance; benchmarkSegment = i; ratio = fraction;
            }
            if (nearest > 225f) { deltaTime = float.NaN; return; }
            playingTime = recordedLap.TimeAt(benchmarkSegment, benchmarkSegment + 1, ratio);
            ReferenceSpeed = Mathf.Lerp(recordedLap[benchmarkSegment].speed, recordedLap[benchmarkSegment + 1].speed, ratio);
            deltaTime = timer.currentLapTime - playingTime;
        }

        private void UpdateAutopilotInOnStatus()
        {
            startup.IsStartup(ReferenceSample.speed);
            Sample runningSample = ReferenceSample;
            Vector3 targetPosition = autopilotSearcher.ProjectedPosition;

            float yawError = RotationCorrector.YawError(vehicle.transform.rotation, runningSample.rotation);

            if (yawError > 90f)
            {
                SetStatus(false);
                return;
            }

            if (IsStartup) //startup block
            {
                lateralCorrector.Correct(targetPosition);
                runningSample = startup.Correct(runningSample);
            }
            else //main block
            {
                lateralCorrector.Correct(targetPosition);
                float currentTime = timer.currentLapTime;
                timeCorrector.Correct(CalculatePlayingTime(), currentTime);
            }

            debugDrawer.Set(targetPosition, lateralCorrector.ApplicationPosition, lateralCorrector.Force);
            WriteInput(runningSample);

        }

        private float CalculatePlayingTime()
        {
            float playingTimeBySampleIndex = ControlLap.TimeAt(autopilotSearcher.StartIndex, autopilotSearcher.EndIndex, autopilotSearcher.Ratio);
            float offset = vehicle.speed > 10f ? positionOffset / vehicle.speed : 0f;
            return playingTimeBySampleIndex - offset;
        }

        protected override void SetStatus(bool isOn)
        {
            if (isOn && (!CanActivate || !HasReference || autopilotSearcher == null)) return;
            if (isOn)
            {
                if (!CanOperate())
                {
                    Debug.LogWarning("Autopilot can't operate from these conditions");
                    return;
                }
            }
            else
            {
                vehicle.data.Set(Channel.Custom, Perrinn424Data.EnableProcessedInput, 0);
            }

            base.SetStatus(isOn);
        }

        private bool CanOperate()
        {

            Quaternion pathRotation = ControlLap.samples[autopilotSearcher.StartIndex].rotation;
            float yawError = RotationCorrector.YawError(vehicle.transform.rotation, pathRotation);

            if (Mathf.Abs(yawError) > 30f)
            {
                return false;
            }

            return true;
        }


        private Sample GetInterpolatedNearestSample()
        {
            Sample start = ControlLap[autopilotSearcher.StartIndex];
            Sample end = ControlLap[autopilotSearcher.EndIndex];
            float t = autopilotSearcher.Ratio;
            Sample interpolatedSample = Sample.Lerp(start, end, t);

            return interpolatedSample;
        }

        private void WriteInput(Sample s)
        {
            vehicle.data.Set(Channel.Custom, Perrinn424Data.EnableProcessedInput, 1);
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputDrsPosition, (int)(s.drsPosition * 10.0f));
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputSteerAngle, (int)(s.steeringAngle * 10000.0f));
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputThrottlePosition, (int)(s.throttle * 100.0f));
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputBrakePosition, (int)(s.brake * 100.0f));
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputGear, s.gear); //TODO
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputLiftAndCoast, s.liftAndCoast);
        }

        private void OnDrawGizmos()
        {
            if(debugDrawer != null)
                debugDrawer.Draw();
        }

        public override float Error => PIDInfo.Error;
        public override float P => PIDInfo.P;
        public override float I => PIDInfo.I;
        public override float D => PIDInfo.D;
        public override float PID => PIDInfo.PID;
        public override float MaxForceP => PIDInfo.MaxForceP;
        public override float MaxForceD => PIDInfo.MaxForceD; //TODO remove MaxForceD

        public override bool IsStartup => startup.isStartUp;
    }
}
