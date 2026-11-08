using UnityEngine;
using VehiclePhysics;

/// <summary>Temporary MGU restriction after contact with the car's physical body boundary.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Perrinn424CarController))]
public class Perrinn424CollisionPenalty : VehicleBehaviour
{
    public BoxCollider bodyCollider;
    [Range(0, 1)] public float limiter = .4f;
    [Min(0)] public float durationSeconds = 5f;

    public float RemainingSeconds => isActiveAndEnabled ? Mathf.Max(0, m_expiresAt - Time.time) : 0;
    public float Limiter => RemainingSeconds > 0 ? Mathf.Clamp01(limiter) : 1f;

    float m_expiresAt;
    Perrinn424CarController m_car;

    public override void OnEnableVehicle()
    {
        m_expiresAt = 0;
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
    }

    // Shared entry point for non-blocking props and ordinary body collisions.
    public void RegisterBodyContact(Collider contact)
    {
        if (!isActiveAndEnabled || bodyCollider == null || !bodyCollider.enabled || contact != bodyCollider) return;
        m_expiresAt = Time.time + Mathf.Max(0, durationSeconds);
    }

    void OnBodyCollision()
    {
        var collision = VehicleBase.currentCollision;
        if (collision == null || bodyCollider == null || !bodyCollider.enabled) return;
        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).thisCollider != bodyCollider) continue;
            // Raw callbacks include collision stay, keeping wall riding penalized.
            // No sound/impulse threshold: even a gentle body contact counts.
            RegisterBodyContact(bodyCollider);
            return;
        }
    }
}
