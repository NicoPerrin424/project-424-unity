using UnityEngine;

namespace Perrinn424.LeMans
{
    /// <summary>
    /// Dynamic track limit marker (cones, bollards, apex boards).
    /// Uses non-blocking trigger so it NEVER stops or traps the car dead.
    /// When struck, instantly launches a lightweight PhysX prop flying into the air ("kepental")
    /// with realistic tumbling impulse.
    /// </summary>
    [DisallowMultipleComponent]
    public class LeMansTrackLimitMarker : MonoBehaviour
    {
        [Tooltip("Mass of the launched prop in kg")]
        public float propMass = 2.5f;

        [Tooltip("Sound clip to play on impact")]
        public AudioClip impactClip;

        private MeshRenderer m_renderer;
        private MeshFilter m_filter;
        private BoxCollider m_trigger;
        private bool m_isTriggered = false;

        private void Awake()
        {
            m_renderer = GetComponent<MeshRenderer>();
            m_filter = GetComponent<MeshFilter>();
            m_trigger = GetComponent<BoxCollider>();

            // Ensure NO solid collision exists on track limit markers so the car is NEVER stopped
            MeshCollider mc = GetComponent<MeshCollider>();
            if (mc != null)
            {
                mc.enabled = false;
                Destroy(mc);
            }

            Collider[] cols = GetComponents<Collider>();
            foreach (Collider c in cols)
            {
                c.isTrigger = true;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (m_isTriggered) return;

            // Only trigger on vehicles (car body, wheels)
            Rigidbody carRb = other.attachedRigidbody;
            if (carRb == null && !other.transform.root.name.Contains("424") && !other.CompareTag("Player"))
            {
                return;
            }

            // Notify the car before this trigger is disabled; keep props non-blocking.
            var penalty = carRb != null ? carRb.GetComponent<Perrinn424CollisionPenalty>() : null;
            if (penalty != null) penalty.RegisterBodyContact(other);
            m_isTriggered = true;

            // Calculate car velocity and launch vector
            Vector3 carVel = (carRb != null) ? carRb.velocity : Vector3.forward * 25f;
            float speed = carVel.magnitude;

            // Hide original static marker
            if (m_renderer != null)
            {
                m_renderer.enabled = false;
            }
            if (m_trigger != null)
            {
                m_trigger.enabled = false;
            }

            // Spawn dynamic flying clone ("kepental")
            LaunchFlyingProp(carVel, speed, other);

            // Auto-restore after 30 seconds
            Invoke(nameof(ResetMarker), 30f);
        }

        private void LaunchFlyingProp(Vector3 carVel, float speed, Collider carCol)
        {
            if (m_filter == null || m_filter.sharedMesh == null) return;

            Bounds bounds = m_filter.sharedMesh.bounds;
            Vector3 worldCenter = transform.TransformPoint(bounds.center);

            GameObject flyingProp = new GameObject($"{gameObject.name}_FlyingProp");
            flyingProp.transform.position = worldCenter;
            flyingProp.transform.rotation = transform.rotation;

            // Mesh visual
            MeshFilter mf = flyingProp.AddComponent<MeshFilter>();
            mf.sharedMesh = m_filter.sharedMesh;

            MeshRenderer mr = flyingProp.AddComponent<MeshRenderer>();
            mr.sharedMaterials = m_renderer != null ? m_renderer.sharedMaterials : null;

            // Collider for landing & tumbling on track surface
            BoxCollider box = flyingProp.AddComponent<BoxCollider>();
            box.size = bounds.size;
            box.center = Vector3.zero;

            // Make sure flying prop NEVER snags, impedes, or blocks the car
            if (carCol != null)
            {
                Transform carRoot = carCol.transform.root;
                Collider[] carColliders = carRoot.GetComponentsInChildren<Collider>(true);
                foreach (Collider c in carColliders)
                {
                    Physics.IgnoreCollision(box, c, true);
                }
            }

            // Rigidbody for realistic physics flight
            Rigidbody rb = flyingProp.AddComponent<Rigidbody>();
            rb.mass = propMass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            // Launch impulse: forward in car direction + violent upward lift + slight spin
            Vector3 horizDir = carVel.normalized;
            if (horizDir.sqrMagnitude < 0.01f) horizDir = transform.forward;
            Vector3 launchDir = (horizDir + Vector3.up * 0.45f + Random.insideUnitSphere * 0.2f).normalized;
            float launchSpeed = Mathf.Max(speed * 0.95f, 18f);

            rb.velocity = launchDir * launchSpeed;
            rb.angularVelocity = new Vector3(
                Random.Range(-25f, 25f),
                Random.Range(-25f, 25f),
                Random.Range(-25f, 25f)
            );

            // Destroy the temporary flying clone after 20 seconds
            Destroy(flyingProp, 20f);
        }

        private void ResetMarker()
        {
            m_isTriggered = false;
            if (m_renderer != null) m_renderer.enabled = true;
            if (m_trigger != null) m_trigger.enabled = true;
        }
    }
}
