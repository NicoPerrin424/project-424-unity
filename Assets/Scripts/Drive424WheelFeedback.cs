using UnityEngine;
using VehiclePhysics.InputManagement;
using ExpMovingAverage = VehiclePhysics.Common.Mathf.ExpMovingAverage;

namespace Perrinn424
{
    internal sealed class Drive424WheelFeedback
    {
        internal const int SteeringRange = 360;
        internal const int DefaultDamping = 100;
        internal const int DefaultFriction = 0;
        internal const int DefaultInertia = 0;
        internal const int DefaultSmoothing = 0;
        const string PreferencePrefix = "Drive424.Wheel.";
        const float MotionFilterSeconds = 0.03f;
        const float MaximumMotionTorque = 0.35f;
        // VPP takes an alpha per unit of time. Measure elapsed time in time constants.
        static readonly float FilterAlpha = 1f - Mathf.Exp(-1f);
        internal static bool Enabled => Application.platform == RuntimePlatform.WindowsPlayer;

        internal static int Damping
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(PreferencePrefix + "TestDamping", DefaultDamping), 0, 200);
            set => PlayerPrefs.SetInt(PreferencePrefix + "TestDamping", Mathf.Clamp(value, 0, 200));
        }

        internal static int Friction
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(PreferencePrefix + "Friction", DefaultFriction), 0, 100);
            set => PlayerPrefs.SetInt(PreferencePrefix + "Friction", Mathf.Clamp(value, 0, 100));
        }

        internal static int Inertia
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(PreferencePrefix + "Inertia", DefaultInertia), 0, 100);
            set => PlayerPrefs.SetInt(PreferencePrefix + "Inertia", Mathf.Clamp(value, 0, 100));
        }

        internal static int Smoothing
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(PreferencePrefix + "Smoothing", DefaultSmoothing), 0, 30);
            set => PlayerPrefs.SetInt(PreferencePrefix + "Smoothing", Mathf.Clamp(value, 0, 30));
        }

        ExpMovingAverage motionFilter;
        ExpMovingAverage torqueFilter;
        InputDevice.ForceFeedback previousDevice;
        internal float DampingGain { get; private set; }
        int friction, inertia, smoothing;
        float previousAngle;
        float velocity;
        float acceleration;
        float steeringTorque;

        internal void Configure()
        {
            DampingGain = Damping / 100f;
            friction = Friction;
            inertia = Inertia;
            smoothing = Smoothing;
            Reset();
        }

        internal void Reset()
        {
            previousDevice = null;
            velocity = acceleration = steeringTorque = 0;
        }

        internal void Apply(InputDevice.ForceFeedback feedback, float angle, float dt, float strength)
        {
            // V2 has already scaled its steering torque and calculated the load-dependent damper.
            float damper = Mathf.Clamp01(feedback.damperCoefficient);
            feedback.damper = false;
            feedback.damperCoefficient = 0;
            float target = feedback.forceMagnitude;
            if (previousDevice != feedback)
            {
                Reset();
                previousDevice = feedback;
                previousAngle = angle;
                steeringTorque = target;
            }

            float motionElapsed = dt / MotionFilterSeconds;
            float previousVelocity = velocity;
            velocity = motionFilter.Update(velocity, (angle - previousAngle) / dt, FilterAlpha, motionElapsed);
            acceleration = motionFilter.Update(acceleration, (velocity - previousVelocity) / dt, FilterAlpha, motionElapsed);
            previousAngle = angle;

            steeringTorque = smoothing > 0
                ? torqueFilter.Update(steeringTorque, target, FilterAlpha, dt * 1000f / smoothing)
                : target;
            float dampingTorque = damper * Mathf.Clamp(velocity / 4f, -1f, 1f);
            float frictionTorque = friction / 1000f * Mathf.Clamp(velocity / 0.15f, -1f, 1f);
            float inertiaTorque = inertia / 1000f * Mathf.Clamp(acceleration / 40f, -1f, 1f);
            float motionTorque = Mathf.Clamp(dampingTorque + frictionTorque + inertiaTorque,
                -MaximumMotionTorque, MaximumMotionTorque);
            feedback.forceMagnitude = strength > 0
                ? Mathf.Clamp(steeringTorque - Mathf.Clamp01(strength) * motionTorque, -1f, 1f)
                : 0;
        }
    }
}
