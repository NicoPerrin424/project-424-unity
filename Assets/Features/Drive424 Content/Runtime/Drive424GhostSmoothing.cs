using UnityEngine;

namespace Perrinn.Drive424
{
    // Smooth only prediction corrections. Forward motion always comes from the echoed snapshot.
    public sealed class Drive424GhostSmoothing
    {
        const float HalfLife = .06f;
        Drive424EchoProtocol.Snapshot previous;
        Vector3 offset;
        Quaternion angle = Quaternion.identity;
        bool initialized;
        public float Correction => offset.magnitude;
        public void Reset() { initialized = false; offset = Vector3.zero; angle = Quaternion.identity; }
        public void Pose(Drive424EchoProtocol.Snapshot state, double now, float deltaTime,
            out Vector3 position, out Quaternion rotation)
        {
            Drive424EchoProtocol.Predict(state, (float)(now - state.sentAt), out position, out rotation);
            if (initialized && state.sequence != previous.sequence) {
                Drive424EchoProtocol.Predict(previous, (float)(now - previous.sentAt), out var oldPosition, out var oldRotation);
                offset += oldPosition - position;
                angle = angle * oldRotation * Quaternion.Inverse(rotation);
                // Teleports and large corrections must not glide through the track.
                if (offset.sqrMagnitude > 4f || Quaternion.Angle(Quaternion.identity, angle) > 20f) {
                    offset = Vector3.zero; angle = Quaternion.identity;
                }
            }
            float decay = Mathf.Exp(-Mathf.Log(2f) * Mathf.Max(0, deltaTime) / HalfLife);
            offset *= decay;
            angle = Quaternion.Slerp(Quaternion.identity, angle, decay);
            position += offset; rotation = angle * rotation;
            previous = state; initialized = true;
        }
    }
}
