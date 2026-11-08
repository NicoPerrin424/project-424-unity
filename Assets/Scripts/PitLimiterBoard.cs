using UnityEngine;

namespace Perrinn424
{
    /// <summary>
    /// Physical, reactive Pit Speed Limiter signboard located at the pit entry/exit of Circuit de la Sarthe.
    /// Equipped with dynamic Rigidbody physics and collision detection so it can be hit and knocked over ("kesepak")
    /// by race cars with realistic tumbling and displacement.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(BoxCollider))]
    public class PitLimiterBoard : MonoBehaviour
    {
        [Header("Physics Settings")]
        [Tooltip("Mass of the sign board in kg")]
        public float boardMass = 12.0f;

        [Tooltip("Impulse multiplier applied on car collision")]
        public float collisionImpulseFactor = 1.4f;

        [Tooltip("Additional upward kick force applied when struck by a car")]
        public float upwardKickForce = 4.0f;

        private Rigidbody m_rb;
        private Vector3 m_initialPosition;
        private Quaternion m_initialRotation;
        private bool m_hasBeenHit = false;

        private void Awake()
        {
            m_rb = GetComponent<Rigidbody>();
            m_initialPosition = transform.position;
            m_initialRotation = transform.rotation;

            ConfigurePhysics();
        }

        private void ConfigurePhysics()
        {
            if (m_rb != null)
            {
                m_rb.mass = boardMass;
                m_rb.drag = 0.4f;
                m_rb.angularDrag = 0.8f;
                m_rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                m_rb.interpolation = RigidbodyInterpolation.Interpolate;
                m_rb.isKinematic = false;
                m_rb.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ | RigidbodyConstraints.FreezeRotation;
            }

            BoxCollider col = GetComponent<BoxCollider>();
            if (col != null)
            {
                col.size = new Vector3(0.42f, 0.55f, 0.35f);
                col.center = new Vector3(0.0f, 0.275f, 0.0f);
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            // Only react when struck by a vehicle or its wheels
            var vehicle = collision.gameObject.GetComponentInParent<VehiclePhysics.VehicleBase>();
            if (vehicle == null && collision.rigidbody != null)
            {
                vehicle = collision.rigidbody.GetComponentInParent<VehiclePhysics.VehicleBase>();
            }

            if (vehicle != null)
            {
                if (m_rb != null)
                {
                    m_rb.constraints = RigidbodyConstraints.None;
                }

                float impactSpeed = collision.relativeVelocity.magnitude;
                if (impactSpeed > 1.0f)
                {
                    m_hasBeenHit = true;
                    Vector3 impactDir = collision.relativeVelocity.normalized;
                    Vector3 kickImpulse = (impactDir + Vector3.up * 0.4f).normalized * (impactSpeed * collisionImpulseFactor * m_rb.mass);
                    kickImpulse += Vector3.up * upwardKickForce;

                    m_rb.AddForceAtPosition(kickImpulse, collision.contacts[0].point, ForceMode.Impulse);
                    m_rb.AddTorque(Random.insideUnitSphere * impactSpeed * 8.0f, ForceMode.Impulse);
                }
            }
        }

        /// <summary>
        /// Reset the board to its original standing position and zero out velocity.
        /// </summary>
        public void ResetPosition()
        {
            if (m_rb != null)
            {
                m_rb.velocity = Vector3.zero;
                m_rb.angularVelocity = Vector3.zero;
                m_rb.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ | RigidbodyConstraints.FreezeRotation;
            }
            transform.position = m_initialPosition;
            transform.rotation = m_initialRotation;
            m_hasBeenHit = false;
        }

        public bool HasBeenHit => m_hasBeenHit;
    }
}
