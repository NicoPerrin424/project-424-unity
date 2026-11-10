using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Perrinn424;

public class MguMotorSpatialTests
{
    [Test]
    public void RepeatedMotorUpdatesPreserveDistanceDependentSpatialBlend()
    {
        var owner = new GameObject("Motor distance regression");
        owner.SetActive(false);
        var axle = new GameObject("Axle source");
        try
        {
            var motor = owner.AddComponent<MGUAudioUpdater>();
            var source = axle.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.minDistance = 1; source.maxDistance = 110;
            source.rolloffMode = AudioRolloffMode.Custom;
            source.SetCustomCurve(AudioSourceCurveType.CustomRolloff,
                new AnimationCurve(new Keyframe(.01f, 1), new Keyframe(.36f, .025f)));
            // The real axle changes from almost 2D close up to almost 3D outside.
            source.SetCustomCurve(AudioSourceCurveType.SpatialBlend,
                new AnimationCurve(new Keyframe(.011f, .05f), new Keyframe(.02f, .997f)));
            motor.referenceGearTexture = 0;
            var mgu = motor.frontMGU;
            mgu.audioSource = source; mgu.rpm = 1000; mgu.mechanical = 4000;
            var update = typeof(MGUAudioUpdater).GetMethod("UpdateMotorSound", BindingFlags.Instance | BindingFlags.NonPublic);
            update.Invoke(motor, new object[] { mgu });
            update.Invoke(motor, new object[] { mgu });
            var actual = mgu.generatedSource.GetCustomCurve(AudioSourceCurveType.SpatialBlend);
            Assert.That(actual.length, Is.EqualTo(2), "Updates must not flatten the spatial blend curve.");
            Assert.That(actual.Evaluate(.011f), Is.EqualTo(.05f).Within(.0001));
            Assert.That(actual.Evaluate(.1f), Is.EqualTo(1).Within(.0001));
            Assert.That(mgu.generatedSource.transform.parent, Is.EqualTo(source.transform));
            Assert.That(mgu.generatedSource.GetCustomCurve(AudioSourceCurveType.CustomRolloff).Evaluate(.5f),
                Is.EqualTo(source.GetCustomCurve(AudioSourceCurveType.CustomRolloff).Evaluate(.5f)).Within(.0001));
            Assert.That(actual.Evaluate(2), Is.EqualTo(1).Within(.0001));
            Assert.That(mgu.generatedSource.GetCustomCurve(AudioSourceCurveType.CustomRolloff).Evaluate(2), Is.Zero);

        }
        finally
        {
            var motor = owner.GetComponent<MGUAudioUpdater>();
            // The fixture runs in Edit Mode. Dispose test-created native objects
            // immediately instead of invoking the Play Mode deferred cleanup.
            if (motor != null && motor.frontMGU.runtimeClip != null)
            {
                Object.DestroyImmediate(motor.frontMGU.runtimeClip);
                motor.frontMGU.runtimeClip = null;
            }
            Object.DestroyImmediate(owner); Object.DestroyImmediate(axle);
        }
    }
}
