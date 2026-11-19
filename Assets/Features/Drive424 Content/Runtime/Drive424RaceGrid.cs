using UnityEngine;
using VehiclePhysics.Timing;

namespace Perrinn.Drive424
{
    public static class Drive424RaceGrid
    {
        // Staggered two-column grid: 4 m lateral separation and 6 m between places.
        public static Vector3 Offset(int rank) => new Vector3((rank % 2 == 1 ? -1 : 1) * 2, 0, -8 - (rank - 1) * 6);
        public static bool TryPose(Perrinn424CarController car, int rank, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (!car || rank < 1 || rank > 5) return false;
            var marks = Object.FindObjectsOfType<LapSectorMark>();
            if (marks.Length > 64) return false;
            LapSectorMark start = null;
            foreach (var mark in marks) {
                if (mark.sector != 0 || mark.gameObject.scene != car.gameObject.scene) continue;
                if (start) return false; // Ambiguous circuit geometry never teleports a car.
                start = mark;
            }
            if (!start) return false;
            var box = start.GetComponent<BoxCollider>();
            Vector3 forward = Vector3.ProjectOnPlane(start.transform.forward, Vector3.up).normalized;
            if (!box || forward.sqrMagnitude < .9f) return false;
            rotation = Quaternion.LookRotation(forward);
            position = start.transform.TransformPoint(box.center) + rotation * Offset(rank);
            var hits = new RaycastHit[16];
            int count = Physics.RaycastNonAlloc(position + Vector3.up * 10, Vector3.down, hits, 40,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return false;
            float distance = float.PositiveInfinity;
            bool surface = false;
            for (int i = 0; i < count; i++) {
                var hit = hits[i];
                if (!hit.collider || hit.collider.attachedRigidbody || hit.normal.y < .8f || hit.distance >= distance) continue;
                distance = hit.distance; position.y = hit.point.y + .05f; surface = true;
            }
            return surface && Drive424PairClone.ClearSpawn(car, position, rotation, true);
        }
    }
}
