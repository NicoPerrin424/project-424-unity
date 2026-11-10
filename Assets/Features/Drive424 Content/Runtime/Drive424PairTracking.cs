using UnityEngine;
namespace Perrinn.Drive424
{
    public enum Drive424PairTrackingMode { CloneTracking, FullAttitudeOnly, OriginalPredictionOnly, OriginalMultiplayer }
    public static class Drive424PairTracking
    {
        public static bool UsesOriginalPrediction(Drive424PairTrackingMode mode) =>
            mode == Drive424PairTrackingMode.OriginalPredictionOnly || mode == Drive424PairTrackingMode.OriginalMultiplayer;
        public static bool UsesFullAttitude(Drive424PairTrackingMode mode) =>
            mode == Drive424PairTrackingMode.FullAttitudeOnly || mode == Drive424PairTrackingMode.OriginalMultiplayer;
        public static Drive424TrackingTarget Predict(Drive424PairTrackingMode mode, Drive424TrackingFilter clone,
            Drive424PairPrediction original, float cloneSeconds, float originalSeconds, Quaternion localRotation)
        {
            bool oldPrediction = UsesOriginalPrediction(mode), fullAttitude = UsesFullAttitude(mode);
            Vector3 position = default, velocity = default, omega = default;
            Quaternion rotation = Quaternion.identity;
            float heading = 0, yawRate = 0;
            if (!oldPrediction) clone.PredictMotion(cloneSeconds, out position, out velocity, out heading, out yawRate);
            if (oldPrediction || fullAttitude) {
                original.Predict(originalSeconds, out var oldPosition, out var oldRotation, out var oldVelocity, out var oldOmega);
                if (oldPrediction) { position = oldPosition; velocity = oldVelocity; heading = oldRotation.eulerAngles.y; yawRate = oldOmega.y * Mathf.Rad2Deg; }
                if (fullAttitude) { rotation = oldRotation; omega = oldOmega; }
            }
            if (!fullAttitude) { rotation = Drive424AxleTracking.HeadingRotation(localRotation, heading); omega = Vector3.up * (yawRate * Mathf.Deg2Rad); }
            return new Drive424TrackingTarget { position = position, velocity = velocity, rotation = rotation, angularVelocity = omega };
        }
    }
}
