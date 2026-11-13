using UnityEngine;
using VehiclePhysics;

/// <summary>Records body contact and temporarily restricts MGU power after track impacts.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Perrinn424CarController))]
public class Perrinn424CollisionPenalty : VehicleBehaviour
{
    public const float MinimumPenaltySpeedKph = 20f;
    public const float DurationSeconds = 4f;
    const float MinimumPenaltySpeed = MinimumPenaltySpeedKph / 3.6f;

    public BoxCollider bodyCollider;
    [Range(0, 1)] public float limiter = .4f;

    public event System.Action BodyContact;
    public bool IsDetectingBodyContact => isActiveAndEnabled && m_car != null && bodyCollider != null && bodyCollider.enabled;

    public float RemainingSeconds => isActiveAndEnabled ? Mathf.Max(0, m_expiresAt - Time.time) : 0;
    public float Limiter => RemainingSeconds > 0 ? Mathf.Clamp01(limiter) : 1f;

    float m_expiresAt;
    float m_contactSpeedSquared;
    Perrinn424CarController m_car;

    public override void OnEnableVehicle()
    {
        m_expiresAt = 0;
        m_contactSpeedSquared = 0;
        m_car = vehicle as Perrinn424CarController;
        if (m_car == null) return;
        m_car.collisionPenalty = this;
        m_car.onRawCollision += OnBodyCollision;
    }

    public override void OnDisableVehicle()
    {
        if (m_car != null)
        {
            m_car.onRawCollision -= OnBodyCollision;
            if (m_car.collisionPenalty == this) m_car.collisionPenalty = null;
        }
        m_car = null;
        m_expiresAt = 0;
        m_contactSpeedSquared = 0;
    }

    public override void FixedUpdateVehicle()
    {
        // Sample before PhysX resolves contacts: a fast impact may stop the car.
        // Magnitude also covers reverse driving and sideways slides.
        m_contactSpeedSquared = m_car != null ? m_car.cachedRigidbody.linearVelocity.sqrMagnitude : 0;
    }

    // Shared entry point for non-blocking props and ordinary body collisions.
    public void RegisterBodyContact(Collider contact, Collider otherCollider = null)
    {
        if (!IsDetectingBodyContact || contact != bodyCollider) return;
        BodyContact?.Invoke();
        if (m_contactSpeedSquared < MinimumPenaltySpeed * MinimumPenaltySpeed) return;
        if (otherCollider != null && otherCollider.GetComponentInParent<Perrinn424CarController>() != null) return;
        m_expiresAt = Time.time + DurationSeconds;
    }

    void OnBodyCollision()
    {
        var collision = VehicleBase.currentCollision;
        if (collision == null || bodyCollider == null || !bodyCollider.enabled) return;
        for (int i = 0; i < collision.contactCount; i++)
        {
            var contact = collision.GetContact(i);
            if (contact.thisCollider != bodyCollider) continue;
            // Raw callbacks include collision stay, keeping wall riding penalized.
            RegisterBodyContact(bodyCollider, contact.otherCollider);
            return;
        }
    }
}
