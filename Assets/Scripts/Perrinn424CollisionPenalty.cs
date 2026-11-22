using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
using VehiclePhysics;

/// <summary>Records body contact and applies the MGU penalty after impacts or a track exit.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Perrinn424CarController))]
public class Perrinn424CollisionPenalty : VehicleBehaviour
{
    public const float MinimumPenaltySpeedKph = 20f;
    public const float DurationSeconds = 4f; // Body contact only.
    public const float MinimumTrackPenaltySeconds = 2f;
    public const float MaximumTrackPenaltySeconds = 8f;
    const float TrackPenaltySecondsPerSecond = 2f;
    const float MinimumPenaltySpeed = MinimumPenaltySpeedKph / 3.6f;

    const float TrackSampleInterval = .02f;
    const float TrackRayStart = 1.5f;
    const float TrackRayLength = 4f;
    const int TrackHitCapacity = 16;
    static readonly ProfilerMarker TrackProbeMarker = new ProfilerMarker("424.TrackLimits");

    public Collider bodyCollider;
    [Range(0, 1)] public float limiter = .4f;

    [SerializeField] Transform leftTrackProbe;
    [SerializeField] Transform rightTrackProbe;
    [SerializeField, Tooltip("Root of the legal road collider hierarchy.")] Transform trackLimitsSurface;
    [SerializeField, Tooltip("Optional name prefix when the hierarchy also contains runoff or barriers.")]
    string trackLimitsColliderPrefix;

    public event System.Action BodyContact;
    public bool IsDetectingBodyContact => isActiveAndEnabled && m_car != null && bodyCollider != null && bodyCollider.enabled;

    public float RemainingSeconds => isActiveAndEnabled ? Mathf.Max(m_expiresAt - Time.time, TrackRemainingSeconds(Time.time)) : 0;
    public float Limiter => RemainingSeconds > 0 ? Mathf.Clamp01(limiter) : 1f;

    float m_expiresAt;
    float m_trackExpiresAt;
    float m_trackExitAt;
    float m_heldTrackSeconds;
    bool m_trackExcursionActive;
    float m_contactSpeedSquared;
    Perrinn424CarController m_car;
    HashSet<Collider> m_trackColliders;
    RaycastHit[] m_trackHits;
    PhysicsScene m_trackPhysics;
    int m_trackLayers;
    double m_nextTrackSample;
    bool m_wasOnTrack;

    public override void OnEnableVehicle()
    {
        m_expiresAt = 0;
        m_trackExpiresAt = 0;
        m_trackExcursionActive = false;
        m_heldTrackSeconds = 0;
        m_wasOnTrack = false;
        m_contactSpeedSquared = 0;
        m_car = vehicle as Perrinn424CarController;
        if (m_car == null) return;
        m_car.collisionPenalty = this;
        m_car.onRawCollision += OnBodyCollision;
        BindTrackLimits();
    }

    public override void OnDisableVehicle()
    {
        if (m_car != null)
        {
            m_car.onRawCollision -= OnBodyCollision;
            if (m_car.collisionPenalty == this) m_car.collisionPenalty = null;
        }
        m_car = null;
        m_trackColliders = null;
        m_trackHits = null;
        m_expiresAt = 0;
        m_trackExpiresAt = 0;
        m_trackExcursionActive = false;
        m_heldTrackSeconds = 0;
        m_wasOnTrack = false;
        m_contactSpeedSquared = 0;
    }

    public override void FixedUpdateVehicle()
    {
        // Sample before PhysX resolves contacts: a fast impact may stop the car.
        // Magnitude also covers reverse driving and sideways slides.
        m_contactSpeedSquared = m_car != null ? m_car.cachedRigidbody.linearVelocity.sqrMagnitude : 0;

        if (m_trackColliders == null || Time.fixedTimeAsDouble + 0.000001 < m_nextTrackSample) return;
        m_nextTrackSample = Time.fixedTimeAsDouble + TrackSampleInterval;
        using (TrackProbeMarker.Auto())
        {
            bool onTrack = ProbeOnTrack(leftTrackProbe.position) || ProbeOnTrack(rightTrackProbe.position);
            UpdateTrackLimits(onTrack, Time.time);
        }
    }

    void UpdateTrackLimits(bool onTrack, float now)
    {
        // An excursion must start on the circuit. The scene can spawn the car off it.
        if (!onTrack && m_wasOnTrack)
        {
            m_heldTrackSeconds = Mathf.Max(0, m_trackExpiresAt - now);
            m_trackExitAt = now;
            m_trackExcursionActive = true;
        }
        else if (onTrack && m_trackExcursionActive)
        {
            m_trackExpiresAt = now + TrackRemainingSeconds(now);
            m_trackExcursionActive = false;
        }
        m_wasOnTrack = onTrack;
    }

    float TrackRemainingSeconds(float now)
    {
        if (!m_trackExcursionActive) return Mathf.Max(0, m_trackExpiresAt - now);
        // Hold any unserved penalty and build the new assessment until legal road returns.
        float assessment = Mathf.Clamp((now - m_trackExitAt) * TrackPenaltySecondsPerSecond,
            MinimumTrackPenaltySeconds, MaximumTrackPenaltySeconds);
        return Mathf.Max(m_heldTrackSeconds, assessment);
    }

    // Shared entry point for non-blocking props and ordinary body collisions.
    public void RegisterBodyContact(Collider contact, Collider otherCollider = null)
    {
        if (!IsDetectingBodyContact || contact != bodyCollider) return;
        BodyContact?.Invoke();
        if (m_contactSpeedSquared < MinimumPenaltySpeed * MinimumPenaltySpeed) return;
        if (otherCollider != null && otherCollider.GetComponentInParent<Perrinn424CarController>() != null) return;
        StartPenalty();
    }

    void StartPenalty() => m_expiresAt = Time.time + DurationSeconds;

    void BindTrackLimits()
    {
        if (trackLimitsSurface == null || leftTrackProbe == null || rightTrackProbe == null) return;

        var colliders = new HashSet<Collider>();
        m_trackLayers = 0;
        foreach (var collider in trackLimitsSurface.GetComponentsInChildren<MeshCollider>())
        {
            if (!collider.enabled || collider.isTrigger ||
                (!string.IsNullOrEmpty(trackLimitsColliderPrefix) &&
                    !collider.name.StartsWith(trackLimitsColliderPrefix, System.StringComparison.Ordinal))) continue;
            colliders.Add(collider);
            m_trackLayers |= 1 << collider.gameObject.layer;
        }

        if (colliders.Count == 0) return;
        m_trackPhysics = trackLimitsSurface.gameObject.scene.GetPhysicsScene();
        m_trackHits = new RaycastHit[TrackHitCapacity];
        m_trackColliders = colliders;
        m_nextTrackSample = Time.fixedTimeAsDouble;
    }

    bool ProbeOnTrack(Vector3 position)
    {
        // Wheels and kerbs can obscure the legal surface. Check the reusable hit buffer.
        int count = m_trackPhysics.Raycast(position + Vector3.up * TrackRayStart, Vector3.down,
            m_trackHits, TrackRayLength, m_trackLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (m_trackColliders.Contains(m_trackHits[i].collider)) return true;

        // A full buffer gives an incomplete answer, so avoid penalizing that sample.
        return count == m_trackHits.Length;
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
