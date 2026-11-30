using UnityEngine;

/// <summary>Rear brake lights with a flashing override during this car's collision restriction.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Perrinn424CollisionPenalty))]
public class Perrinn424CollisionWarningLights : MonoBehaviour
{
    public Renderer[] lamps = new Renderer[0];

    Perrinn424CollisionPenalty m_penalty;
    Perrinn424CarController m_car;
    double m_startedAt;
    bool m_warning;

    void OnEnable()
    {
        m_penalty = GetComponent<Perrinn424CollisionPenalty>();
        m_car = GetComponent<Perrinn424CarController>();
        m_warning = false;
        SetLamps(false);
    }

    void Update()
    {
        Refresh(Time.timeAsDouble);
    }

    void Refresh(double simulationTime)
    {
        bool warning = m_penalty != null && m_penalty.RemainingSeconds > 0 && m_penalty.TorqueFraction < 1;
        if (warning && !m_warning) m_startedAt = simulationTime;
        m_warning = warning;
        // Four simultaneous flashes per simulation second; pause freezes the phase.
        // Use processed braking so manual, autopilot and cloned-car inputs agree.
        bool braking = m_car != null && m_car.isActiveAndEnabled
            && m_car.brakePosition > m_car.brakePressureThreshold;
        SetLamps(warning ? (simulationTime - m_startedAt) % .25 < .125 : braking);
    }

    // Describe the local controller's output, including its existing flash phase.
    // The relay/remote renderer never decides whether a warning should be active.
    public void CaptureVisualState(double simulationTime, out bool flashing, out bool steady, out float phase)
    {
        flashing = isActiveAndEnabled && m_warning;
        steady = false;
        if (isActiveAndEnabled && !flashing && lamps != null)
            foreach (var lamp in lamps) if (lamp != null && lamp.enabled) { steady = true; break; }
        phase = flashing ? Mathf.Repeat((float)(simulationTime - m_startedAt), .25f) : 0;
    }

    void OnDisable()
    {
        m_warning = false;
        SetLamps(false);
    }

    void SetLamps(bool illuminated)
    {
        foreach (var lamp in lamps)
            if (lamp != null) lamp.enabled = illuminated;
    }
}
