using UnityEngine;

namespace Perrinn.Drive424
{
    // Transfer the received root's clearance to the predicted road surface. Never
    // reads a physics clone or an autopilot line; adds no physics actors or forces.
    public sealed class Drive424RoadHeight
    {
        public const double QueryInterval = 1d / 120;
        public const int HitCapacity = 16;
        readonly RaycastHit[] hits = new RaycastHit[HitCapacity];
        uint sequence, epoch;
        bool hasReference, sourceSupported, targetSupported;
        float clearance;
        Vector3 targetPoint, targetNormal;
        double nextQuery, supportAt;
        public Vector3 TargetNormal => targetNormal;
        public void Reset()
        {
            hasReference = sourceSupported = targetSupported = false;
            nextQuery = supportAt = 0;
        }
        public bool TryAdjust(Drive424PairProtocol.State received, uint referenceEpoch, double now,
            Vector3 presented, out Vector3 adjusted)
        {
            adjusted = presented;
            if (!Finite(presented) || !Finite(received.position) || !Finite(received.velocity)
                || double.IsNaN(now) || double.IsInfinity(now)) { Reset(); return false; }
            if (hasReference && (epoch != referenceEpoch || now < supportAt)) Reset();
            if (now >= nextQuery) {
                nextQuery = now + QueryInterval; // At most two casts; no catch-up or retries.
                if (!hasReference || sequence != received.sequence) {
                    hasReference = true; sequence = received.sequence; epoch = referenceEpoch;
                    sourceSupported = Surface(received.position, out var point, out var normal);
                    if (sourceSupported) {
                        clearance = received.position.y - point.y;
                        float roadVelocity = -(normal.x * received.velocity.x + normal.z * received.velocity.z) / normal.y;
                        // Contact is not transmitted. Reject clearly airborne/penetrating
                        // roots and fast motion away from the support plane.
                        sourceSupported = clearance >= -.15f && clearance <= .2f
                            && Mathf.Abs(received.velocity.y - roadVelocity) <= 3;
                    }
                }
                targetSupported = sourceSupported && Surface(presented, out targetPoint, out targetNormal);
                supportAt = now;
            }
            // A kerb edge / mesh bevel can be the nearest surface while its normal
            // implies a vertical speed unrelated to the received vehicle motion.
            // Do not turn that single hit into a launch/impact prediction.
            if (targetSupported) {
                float targetRoadVelocity=-(targetNormal.x*received.velocity.x+targetNormal.z*received.velocity.z)/targetNormal.y;
                if(Mathf.Abs(targetRoadVelocity-received.velocity.y)>3)return false;
            }
            if (!sourceSupported || !targetSupported || now - supportAt > .025
                || (presented - targetPoint).sqrMagnitude > 9) return false;
            // Above 120 render FPS, advance over the last queried support plane for
            // at most 25 ms / three metres instead of holding a staircase height.
            float roadY = targetPoint.y - (targetNormal.x * (presented.x - targetPoint.x)
                + targetNormal.z * (presented.z - targetPoint.z)) / targetNormal.y;
            adjusted.y = roadY + clearance;
            return !float.IsNaN(adjusted.y) && !float.IsInfinity(adjusted.y);
        }
        bool Surface(Vector3 origin, out Vector3 point, out Vector3 normal)
        {
            point = default; normal = Vector3.up;
            int count = Physics.RaycastNonAlloc(origin + Vector3.up * 1.5f, Vector3.down, hits, 3,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return false; // Never select from truncated hits.
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++) {
                var hit = hits[i];
                if (!hit.collider || hit.collider.attachedRigidbody || hit.normal.y < .5f || hit.distance >= nearest) continue;
                nearest = hit.distance; point = hit.point; normal = hit.normal;
            }
            return !float.IsPositiveInfinity(nearest);
        }
        static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
