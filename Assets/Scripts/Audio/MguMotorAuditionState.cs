#if UNITY_EDITOR
using UnityEngine;
using Perrinn424;

// Per-instance authoring values survive an Editor assembly reload during an audition.
[AddComponentMenu("")]
public sealed class MguMotorAuditionState : MonoBehaviour
{
    public MGUAudioUpdater motor;
    public bool captured, revised;
    public float pitch, texture;
    public MguSoundDynamics dynamics;

    public void Capture(MGUAudioUpdater target)
    {
        if (captured) return;
        motor = target;
        revised = target.useReferenceMotorSound;
        pitch = target.referencePitchMultiplier;
        texture = target.referenceGearTexture;
        dynamics = target.volumeResponse;
        captured = true;
    }

    public void Restore()
    {
        if (!captured || motor == null) return;
        // Leaving the historical comparison always returns to the project default.
        motor.useReferenceMotorSound = true;
        motor.referencePitchMultiplier = pitch;
        motor.referenceGearTexture = texture;
        motor.volumeResponse = dynamics;
        captured = false;
    }
}
#endif
