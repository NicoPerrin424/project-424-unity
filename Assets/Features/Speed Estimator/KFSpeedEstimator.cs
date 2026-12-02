using Perrinn424.TelemetryLapSystem;
using UnityEngine;
using UnityEngine.Assertions;
using VehiclePhysics;
using VehiclePhysics.Timing;

namespace Perrinn424.SpeedEstimatorSystem
{
    public class KFSpeedEstimator : VehicleBehaviour
    {
        private const float MinimumSlipSpeed = 1f; // m/s
        private const string WheelChannel = "nWheelFL";

        [SerializeField]
        private LapTimer lapTimer;

        [SerializeField]
        private Channels channels;

        public float KFSpeed => (float)filter.Speed;
        public float KFError { get; private set; }
        public float EstimatedLapDistance { get; private set; }

        private readonly SpeedKalmanFilter filter = new SpeedKalmanFilter();
        private Telemetry.ChannelGroupInfo wheelTelemetry;
        private bool replayInputs;

        // Called on an inactive replay clone, before vehicle registration. The
        // estimator owns its filter and reads this car, without a scene lap timer
        // or the optional display's VPTelemetryProvider.
        internal void ConfigureForReplay()
        {
            replayInputs = true;
            lapTimer = null;
        }
        private int lastWheelFrame;
        private double lastUpdate = double.NegativeInfinity;

        public void GetEstimatedAxleSlip(out float front, out float rear)
        {
            GetEstimatedAxleSpeeds(out front, out rear);
            float speed = KFSpeed;
            front = speed >= MinimumSlipSpeed ? (front - speed) / speed : float.NaN;
            rear = speed >= MinimumSlipSpeed ? (rear - speed) / speed : float.NaN;
        }

        // Equivalent tyre surface speed in m/s; available at rest without dividing by vehicle speed.
        public void GetEstimatedAxleSpeeds(out float front, out float rear)
        {
            front = rear = float.NaN;
            float speed = KFSpeed;
            if (!isActiveAndEnabled || !filter.Initialized || !(speed >= 0f)
                || !IsFinite(speed) || Time.fixedTimeAsDouble - lastUpdate > 2 * Time.fixedDeltaTime
                || !(vehicle is Perrinn424CarController car))
                return;

            int[] motorData = car.data.Get(Channel.Custom);
            front = EstimateAxleSpeed(motorData[Perrinn424Data.FrontMguBase + Perrinn424Data.Rpm],
                car.frontDifferential.gearRatio);
            rear = EstimateAxleSpeed(motorData[Perrinn424Data.RearMguBase + Perrinn424Data.Rpm],
                car.rearDifferential.gearRatio);
        }

        private static float EstimateAxleSpeed(int motorMilliRpm, float finalDriveRatio)
        {
            if (!(finalDriveRatio > 0) || !IsFinite(finalDriveRatio))
                return float.NaN;

            return (float)(motorMilliRpm * (SpeedKalmanFilter.RpmToMetresPerSecond / 1000.0) / finalDriveRatio);
        }

        public override void OnEnableVehicle()
        {
            filter.Reset();
            lastUpdate = double.NegativeInfinity;
            if (vehicle is Perrinn424CarController car)
                car.SpeedEstimator = this;
            wheelTelemetry = null;
            lastWheelFrame = -1;
            KFError = 0;
            if (lapTimer != null)
                lapTimer.onBeginLap += ResetLapDistance;
        }

        public override void OnDisableVehicle()
        {
            if (vehicle is Perrinn424CarController car && car.SpeedEstimator == this)
                car.SpeedEstimator = null;
            if (lapTimer != null)
                lapTimer.onBeginLap -= ResetLapDistance;
        }

        private void ResetLapDistance()
        {
            EstimatedLapDistance = 0;
        }

        public override void FixedUpdateVehicle()
        {
            if (replayInputs)
            {
                UpdateReplayEstimate();
                return;
            }

            var telemetry = vehicle.telemetry;
            int frame = telemetry.latest.frame;
            if (frame <= 0)
                return;

            if (wheelTelemetry == null)
            {
                channels.Reset(vehicle);
                bool valid = channels.AreAllChannelsValid();
                Assert.IsTrue(valid, "KFSpeedEstimator channels are not valid. Please check");
                if (!valid)
                    return;

                wheelTelemetry = telemetry.channels[telemetry.GetChannelIndex(WheelChannel)].group;
            }

            double acceleration = channels.GetValue(0) * 9.81;
            double throttle = channels.GetValue(1) / 100.0;
            double brake = channels.GetValue(2) / 100.0;
            if (!IsFinite(acceleration) || !IsFinite(throttle) || !IsFinite(brake))
                return;

            float step = Time.fixedDeltaTime;
            filter.Predict(step, acceleration);

            // VPP holds the previous RPM values between polls. Use each polled frame once.
            int wheelInterval = wheelTelemetry.updateInterval;
            if (wheelInterval > 0 && frame % wheelInterval == 0 && frame != lastWheelFrame)
            {
                lastWheelFrame = frame;
                float frontLeft = channels.GetValue(3);
                float frontRight = channels.GetValue(4);
                float rearLeft = channels.GetValue(5);
                float rearRight = channels.GetValue(6);
                if (IsFinite(frontLeft) && IsFinite(frontRight) && IsFinite(rearLeft) && IsFinite(rearRight))
                    filter.CorrectFromWheels(frontLeft, frontRight, rearLeft, rearRight, acceleration, throttle, brake);
            }

            lastUpdate = Time.fixedTimeAsDouble;
            EstimatedLapDistance += KFSpeed * step;
            KFError = 100f * (KFSpeed - vehicle.speed) / Mathf.Max(10f / 3.6f, vehicle.speed);
        }

        private void UpdateReplayEstimate()
        {
            if (!(vehicle is Perrinn424CarController car) || car.paused)
                return;

            var telemetry = car.telemetry;
            int frame = telemetry.latest.frame;
            if (frame <= 0)
                return;
            if (wheelTelemetry == null)
            {
                int index = telemetry.GetChannelIndex(WheelChannel);
                if (index < 0)
                    return;
                wheelTelemetry = telemetry.channels[index].group;
            }

            float step = Time.fixedDeltaTime;
            // Prediction-only cars do no estimator work. On physics re-entry,
            // discard the pre-gap filter instead of integrating across silence.
            if (Time.fixedTimeAsDouble - lastUpdate > 2 * step)
            {
                filter.Reset();
                lastWheelFrame = -1;
            }
            double acceleration = car.localAcceleration.z;
            double throttle = car.throttlePosition / 100.0;
            double brake = car.brakePosition / 100.0;
            if (!IsFinite(acceleration) || !IsFinite(throttle) || !IsFinite(brake))
                return;

            filter.Predict(step, acceleration);
            int interval = wheelTelemetry.updateInterval;
            if (interval > 0 && frame % interval == 0 && frame != lastWheelFrame)
            {
                lastWheelFrame = frame;
                int rear = car.GetAxleCount() - 1;
                double fl = WheelRpm(car, 0, VehicleBase.WheelPos.Left);
                double fr = WheelRpm(car, 0, VehicleBase.WheelPos.Right);
                double rl = WheelRpm(car, rear, VehicleBase.WheelPos.Left);
                double rr = WheelRpm(car, rear, VehicleBase.WheelPos.Right);
                if (IsFinite(fl) && IsFinite(fr) && IsFinite(rl) && IsFinite(rr))
                    filter.CorrectFromWheels(fl, fr, rl, rr, acceleration, throttle, brake);
            }
            lastUpdate = Time.fixedTimeAsDouble;
            EstimatedLapDistance += KFSpeed * step;
            KFError = 100f * (KFSpeed - car.speed) / Mathf.Max(10f / 3.6f, car.speed);
        }

        private static double WheelRpm(VehicleBase car, int axle, VehicleBase.WheelPos side)
        {
            return car.wheelState[car.GetWheelIndex(axle, side)].angularVelocity * (60.0 / (2.0 * System.Math.PI));
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
