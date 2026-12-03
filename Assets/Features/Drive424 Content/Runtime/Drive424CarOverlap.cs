using UnityEngine;

namespace Perrinn.Drive424
{
    // One exact hull-pair query per visibility update, only after bounds overlap.
    // Spatial easing has no time lag, including on a fast pass or relocation.
    public sealed class Drive424CarOverlap : System.IDisposable
    {
        public const float InvisiblePenetration = .2f;
        public const float ReappearClearance = 1.5f;
        const int MaximumClearanceSteps = 16;
        readonly Collider owner, remote;
        readonly Bounds ownerBounds, remoteBounds;
        readonly bool hasBounds;
        bool hidden;
        GameObject queries;
        Collider ownerQuery, remoteQuery;
        public Drive424CarOverlap(Perrinn424CarController owner, Perrinn424CarController remote)
            : this(Hull(owner), Hull(remote)) { }
        public Drive424CarOverlap(Collider owner, Collider remote)
        {
            this.owner = owner; this.remote = remote;
            bool a = LocalBounds(owner, out ownerBounds), b = LocalBounds(remote, out remoteBounds);
            hasBounds = a && b;
        }
        static Collider Hull(Perrinn424CarController car) => car ? car.GetComponent<Perrinn424CollisionPenalty>()?.bodyCollider : null;
        static bool LocalBounds(Collider collider, out Bounds bounds)
        {
            // Cache geometry rather than Collider.bounds: prediction-only LOD disables
            // the collider, but its rendered shape must still drive the visual overlap.
            if (collider is MeshCollider mesh && mesh.sharedMesh) { bounds = mesh.sharedMesh.bounds; return true; }
            if (collider is BoxCollider box) { bounds = new Bounds(box.center, box.size); return true; }
            bounds = default; return false;
        }
        public float Opacity
        {
            get {
                if (!owner || !remote) return 1;
                bool boundsOverlap = true;
                if (hasBounds) {
                    var aBounds = WorldBounds(owner.transform, ownerBounds); var bBounds = WorldBounds(remote.transform, remoteBounds);
                    boundsOverlap = aBounds.Intersects(bBounds);
                    var gap = Vector3.Max(Vector3.zero, Vector3.Max(aBounds.min - bBounds.max, bBounds.min - aBounds.max));
                    if (!boundsOverlap && (!hidden || gap.magnitude >= ReappearClearance + InvisiblePenetration)) {
                        hidden = false; return 1;
                    }
                }
                // Unlike bounding boxes, the real convex body volumes do not report
                // false overlap alongside a rotated car or around a chamfered corner.
                if (!owner.enabled || !remote.enabled || !owner.gameObject.activeInHierarchy || !remote.gameObject.activeInHierarchy)
                    EnsureQueries();
                var a = ownerQuery ? ownerQuery : owner; var b = remoteQuery ? remoteQuery : remote;
                if (ownerQuery) ownerQuery.transform.localScale = owner.transform.lossyScale;
                if (remoteQuery) remoteQuery.transform.localScale = remote.transform.lossyScale;
                float depth = 0;
                bool overlap = boundsOverlap && Physics.ComputePenetration(a, owner.transform.position, owner.transform.rotation,
                    b, remote.transform.position, remote.transform.rotation, out _, out depth);
                if (overlap) {
                    float opacity = FromPenetration(depth);
                    hidden |= opacity == 0;
                    return hidden ? 0 : opacity;
                }
                if (!hidden) return 1;
                float restored = Mathf.SmoothStep(0, 1, (Clearance(a, b) - ReappearClearance) / InvisiblePenetration);
                if (restored == 1) hidden = false;
                return restored;
            }
        }
        float Clearance(Collider a, Collider b)
        {
            // Alternating closest points finds the separating direction for convex hulls.
            // Supporting planes give a conservative lower bound: an unfinished search
            // can delay a reveal, but can never reveal a car inside the 1.5-metre gap.
            // At most 32 closest-point queries, only for a previously hidden nearby pair.
            var point = remote.transform.TransformPoint(remoteBounds.center);
            float clearance = 0;
            for (int step = 0; step < MaximumClearanceSteps; step++) {
                var first = Physics.ClosestPoint(point, a, owner.transform.position, owner.transform.rotation);
                var normal = (point - first).normalized;
                point = Physics.ClosestPoint(first, b, remote.transform.position, remote.transform.rotation);
                var separation = point - first; float distance = separation.magnitude;
                if (distance < .0001f) return 0;
                var direction = separation / distance;
                // first supports the owner along normal; point supports the remote
                // against direction. Bound the change of direction by the owner's
                // containing box, without reading mesh vertices in a built player.
                var change = direction - normal;
                var local = owner.transform.localToWorldMatrix.transpose.MultiplyVector(change);
                float excess = Vector3.Dot(owner.transform.TransformPoint(ownerBounds.center) - first, change)
                    + Vector3.Dot(ownerBounds.extents, new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z)));
                float lower = distance - excess;
                clearance = Mathf.Max(clearance, lower);
                if (distance - clearance <= .001f || clearance >= ReappearClearance + InvisiblePenetration) break;
            }
            return clearance;
        }
        void EnsureQueries()
        {
            if (queries) return;
            // Unity 2021 cannot query a disabled collider. Separate, query-only shapes
            // preserve the LOD/contact safeguards; never re-enable the car's colliders.
            queries = new GameObject("Car overlap queries") { hideFlags = HideFlags.HideAndDontSave };
            queries.SetActive(false);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(queries, owner.gameObject.scene);
            var body = queries.AddComponent<Rigidbody>(); body.isKinematic = true;
            body.useGravity = false; body.detectCollisions = false;
            ownerQuery = CopyShape(owner); remoteQuery = CopyShape(remote);
            queries.SetActive(true);
        }
        Collider CopyShape(Collider source)
        {
            var child = new GameObject("Overlap hull") { hideFlags = HideFlags.HideAndDontSave };
            child.transform.SetParent(queries.transform, false);
            child.transform.localScale = source.transform.lossyScale;
            if (source is MeshCollider mesh) {
                var copy = child.AddComponent<MeshCollider>(); copy.cookingOptions = mesh.cookingOptions;
                copy.sharedMesh = mesh.sharedMesh; copy.convex = mesh.convex; return copy;
            }
            if (source is BoxCollider box) {
                var copy = child.AddComponent<BoxCollider>(); copy.center = box.center; copy.size = box.size; return copy;
            }
            return null; // Authored 424 body hulls are convex meshes; never guess a replacement volume.
        }
        public void Dispose()
        {
            if (!queries) return;
            if (Application.isPlaying) Object.Destroy(queries); else Object.DestroyImmediate(queries);
            queries = null; ownerQuery = null; remoteQuery = null;
        }
        static Bounds WorldBounds(Transform hull, Bounds local)
        {
            var matrix = hull.localToWorldMatrix;
            var x = matrix.MultiplyVector(Vector3.right * local.extents.x);
            var y = matrix.MultiplyVector(Vector3.up * local.extents.y);
            var z = matrix.MultiplyVector(Vector3.forward * local.extents.z);
            var extent = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return new Bounds(matrix.MultiplyPoint3x4(local.center), extent * 2);
        }
        public static float FromPenetration(float depth) => 1 - Mathf.SmoothStep(0, 1, depth / InvisiblePenetration);
    }
}
