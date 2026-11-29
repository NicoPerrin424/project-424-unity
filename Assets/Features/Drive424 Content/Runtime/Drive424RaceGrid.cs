using UnityEngine;
using VehiclePhysics.Timing;

namespace Perrinn.Drive424
{
    public static class Drive424RaceGrid
    {
        // 75% longer than the original grid; preserve pole and the 6.8 m columns.
        public static Vector3 Offset(int rank) => new Vector3((rank % 2 == 1 ? -1 : 1) * 3.4f, 0, -8 - (rank - 1) * 14);
        // Reviewed road-centre survey, sampled every 14 m along the centreline.
        // Only Silverstone's final four places turn into the bend. These fixed
        // anchors avoid road scans and keep human and exported replay grids equal.
        static readonly Vector3[] SilverstoneBend = {
            new Vector3(-2.753567f, -92.703350f, -12.604860f),
            new Vector3(9.729614f, -102.000500f, -40.039610f),
            new Vector3(14.524920f, -116.788500f, -47.618230f),
            new Vector3(29.574850f, -120.626800f, -52.372310f)
        };
        public static bool TryPose(Perrinn424CarController car, int rank, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (!car || rank < 1 || rank > Drive424LiveConnection.Capacity) return false;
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
            // LapSectorMark detects at the entry face, not at the collider centre.
            var origin = start.transform.TransformPoint(box.center - Vector3.forward * box.size.z * .5f);
            bool silverstone = false;
            switch (car.gameObject.scene.name) {
                case "424 Silverstone Scene": origin += rotation * Vector3.right * .65f; silverstone = true; break;
                case "424 Spa Scene":
                    // Spa's F1 race start is distinct from its timing/control line.
                    var anchor = start.transform.parent.Find("Race Start");
                    if (!anchor) return false;
                    origin = anchor.position;
                    forward = Vector3.ProjectOnPlane(anchor.forward, Vector3.up).normalized;
                    if (forward.sqrMagnitude < .9f) return false;
                    rotation = Quaternion.LookRotation(forward);
                    break;
                case "424 Le Mans Scene": origin += rotation * Vector3.right * 5.5f; break;
                case "424 Nordschleife Scene":
                    // The final long straight before the closing corners. This grid anchor
                    // is independent of the existing finish/timing marker.
                    origin = new Vector3(-546.986f, 93.05f, 1512.063f);
                    rotation = Quaternion.Euler(0, 59.4f, 0);
                    break;
                default: return false;
            }
            position = origin + rotation * Offset(rank);
            if (silverstone && rank >= 7) {
                var bend = SilverstoneBend[rank - 7];
                position = origin + rotation * new Vector3(bend.x, 0, bend.y);
                rotation *= Quaternion.Euler(0, bend.z, 0);
            }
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
