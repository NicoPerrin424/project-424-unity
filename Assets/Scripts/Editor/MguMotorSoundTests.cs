using System;
using NUnit.Framework;
using Perrinn424;

public class MguMotorSoundTests
{
    static float[] Sound(float rpm, float torque, int rate = 48000)
    {
        var model = new MguMotorSound(rate);
        model.SetOperatingPoint(rpm, torque, 400);
        var settle = new float[rate / 2];
        model.Render(settle);
        var samples = new float[rate / 10];
        model.Render(samples);
        return samples;
    }

    [Test]
    public void StationaryMotorIsSilentEvenUnderTorque()
    {
        Assert.That(Sound(0, 400), Is.All.EqualTo(0));
    }

    [Test]
    public void EqualRpmAndLoadHaveDifferentDriveAndRegenTimbres()
    {
        var power = Sound(10000, 250);
        var regen = Sound(10000, -250);
        double difference = 0;
        for (int i = 0; i < power.Length; i++) difference += Math.Abs(power[i] - regen[i]);
        Assert.That(difference / power.Length, Is.GreaterThan(.01));
    }

    [Test]
    public void PowerSignClassifiesReversePropulsionAndRegen()
    {
        CollectionAssert.AreEqual(Sound(10000, 200), Sound(-10000, -200));
        CollectionAssert.AreEqual(Sound(10000, -200), Sound(-10000, 200));
    }

    [TestCase(8000)]
    [TestCase(44100)]
    [TestCase(48000)]
    public void FullRangeAndOverloadRemainFiniteAndBelowClipping(int rate)
    {
        for (int rpm = 0; rpm <= 40000; rpm += 5000)
            foreach (float torque in new[] { -10000f, 0, 10000f })
                foreach (float value in Sound(rpm, torque, rate))
                {
                    Assert.That(float.IsNaN(value) || float.IsInfinity(value), Is.False);
                    Assert.That(Math.Abs(value), Is.LessThan(.6));
                }
    }

    [Test]
    public void LoadTransitionsAreSmoothed()
    {
        var model = new MguMotorSound(48000);
        model.SetOperatingPoint(10000, 400, 400);
        model.Render(new float[48000]);
        model.SetOperatingPoint(10000, -400, 400);
        var changed = new float[4800];
        model.Render(changed);
        double maxStep = 0;
        for (int i = 1; i < changed.Length; i++)
            maxStep = Math.Max(maxStep, Math.Abs(changed[i] - changed[i - 1]));
        Assert.That(maxStep, Is.LessThan(.35));
    }

    [Test]
    public void InvalidTelemetryFadesToSilence()
    {
        var model = new MguMotorSound(48000);
        model.SetOperatingPoint(10000, 400, 400);
        model.Render(new float[48000]);
        model.SetOperatingPoint(float.NaN, float.PositiveInfinity, 0);
        model.Render(new float[48000]);
        var quiet = new float[100];
        model.Render(quiet);
        foreach (float value in quiet) Assert.That(Math.Abs(value), Is.LessThan(1e-6));
    }

    [Test]
    public void TextureIsRepeatableButIndependentBetweenAxles()
    {
        var a = new MguMotorSound(48000, 424);
        var b = new MguMotorSound(48000, 425);
        var repeat = new MguMotorSound(48000, 424);
        foreach (var sound in new[] { a, b, repeat }) sound.SetOperatingPoint(10000, 400, 400);
        var aa = new float[4800]; var bb = new float[4800]; var rr = new float[4800];
        a.Render(aa); b.Render(bb); repeat.Render(rr);
        CollectionAssert.AreEqual(aa, rr);
        Assert.That(aa, Is.Not.EqualTo(bb));
    }

    [Test]
    public void HarmonicBalanceStaysNearSelectedLondonReferenceWindows()
    {
        // Relative harmonic levels only: the recording cannot establish motor RPM.
        var targets = new[] {
            new[] { -15.10, -18.45, -18.70, -26.52, -30.15 },
            new[] { -10.47, -11.02, -15.39, -21.66, -23.13 }
        };
        for (int state = 0; state < 2; state++)
        {
            float[] samples = Sound(10000, state == 0 ? 400 : -400);
            double primary = Amplitude(samples, 1000);
            for (int order = 2; order <= 6; order++)
            {
                double db = 20 * Math.Log10(Amplitude(samples, order * 1000) / primary);
                Assert.That(db, Is.EqualTo(targets[state][order - 2]).Within(3));
            }
        }
    }

    static double Amplitude(float[] samples, double frequency)
    {
        double real = 0, imaginary = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double angle = 2 * Math.PI * frequency * i / 48000;
            real += samples[i] * Math.Cos(angle);
            imaginary += samples[i] * Math.Sin(angle);
        }
        return Math.Sqrt(real * real + imaginary * imaginary);
    }

    [Test]
    public void LiveAxleUnitsNormalizeToTheHistoricalRotorRangeWithoutChangingPower()
    {
        var live = new MguMotorSound(48000);
        var rotor = new MguMotorSound(48000);
        live.SetOperatingPoint(1000, 4000, 400, 10);
        rotor.SetOperatingPoint(10000, 400, 400);
        var a = new float[48000]; var b = new float[48000];
        live.Render(a); rotor.Render(b);
        CollectionAssert.AreEqual(a, b);
    }

    [Test]
    public void StereoDspFramesAdvanceTheOscillatorOnceAndMatchMono()
    {
        var mono = new MguMotorSound(48000);
        var stereo = new MguMotorSound(48000);
        mono.SetOperatingPoint(1000, 4000, 400, 10);
        stereo.SetOperatingPoint(1000, 4000, 400, 10);
        var a = new float[512]; var b = new float[1024];
        mono.Render(a); stereo.RenderInterleaved(b, 2);
        for (int i = 0; i < a.Length; i++)
        {
            Assert.That(b[2 * i], Is.EqualTo(a[i]));
            Assert.That(b[2 * i + 1], Is.EqualTo(a[i]));
        }
    }

    [Test]
    public void PitchTrimLowersToneWhileKeepingNormalizedLoadAndTexture()
    {
        var model = new MguMotorSound(48000);
        model.SetOperatingPoint(1000, 4000, 400, 10, .85f);
        model.Render(new float[48000]);
        var samples = new float[4800];
        model.Render(samples);
        // Full-load primary amplitude remains ~.245, now at 850 Hz instead of 1000.
        Assert.That(2 * Amplitude(samples, 850) / samples.Length, Is.EqualTo(.245).Within(.005));
        Assert.That(Amplitude(samples, 850), Is.GreaterThan(20 * Amplitude(samples, 1000)));
    }

    [Test]
    public void NativeSpatialGainAndPanArePreservedPerChannel()
    {
        var reference = new MguMotorSound(48000);
        var spatial = new MguMotorSound(48000);
        reference.SetOperatingPoint(1000, 4000, 400, 10, .85f);
        spatial.SetOperatingPoint(1000, 4000, 400, 10, .85f);
        var mono = new float[512]; var stereo = new float[1024];
        for (int i = 0; i < 512; i++) { stereo[2*i] = .02f; stereo[2*i+1] = .08f; }
        reference.Render(mono); spatial.RenderInterleaved(stereo, 2, true);
        for (int i = 0; i < 512; i++)
        {
            Assert.That(stereo[2*i], Is.EqualTo(mono[i] * .02f));
            Assert.That(stereo[2*i+1], Is.EqualTo(mono[i] * .08f));
        }
    }

    [Test]
    public void SilentNativeInputStaysSilentWithAnActiveMotor()
    {
        var motor = new MguMotorSound(48000);
        motor.SetOperatingPoint(1000, 4000, 400, 10, .85f);
        var silent = new float[1024];
        motor.RenderInterleaved(silent, 2, true);
        Assert.That(silent, Is.All.EqualTo(0));
    }
    static float[] DynamicSound(float torque, MguSoundDynamics dynamics)
    {
        var model = new MguMotorSound(48000);
        model.SetDynamics(dynamics);
        model.SetOperatingPoint(10000, torque, 400);
        model.Render(new float[48000]);
        var result = new float[4800];
        model.Render(result);
        return result;
    }

    static double Rms(float[] values)
    {
        double sum = 0;
        foreach (float value in values) sum += value * value;
        return Math.Sqrt(sum / values.Length);
    }

    [Test]
    public void DefaultDynamicsPreserveTheExistingSignal()
    {
        var model = new MguMotorSound(48000);
        model.SetOperatingPoint(10000, 200, 400);
        model.Render(new float[48000]);
        var samples = new float[4800]; model.Render(samples);
        CollectionAssert.AreEqual(samples, DynamicSound(200, MguSoundDynamics.Default));
    }

    [Test]
    public void PowerAndRegenGainsAreIndependentAndCanMute()
    {
        var dynamics = MguSoundDynamics.Default;
        dynamics.regenVolume = 1.5f;
        Assert.That(Rms(DynamicSound(-200, dynamics)) / Rms(DynamicSound(-200, MguSoundDynamics.Default)), Is.EqualTo(1.5).Within(.001));
        CollectionAssert.AreEqual(DynamicSound(200, dynamics), DynamicSound(200, MguSoundDynamics.Default));
        dynamics.powerVolume = 0;
        Assert.That(Rms(DynamicSound(200, dynamics)), Is.LessThan(1e-8));
        Assert.That(dynamics.VolumeFor(-10000, 200), Is.EqualTo(1.5));
        Assert.That(dynamics.VolumeFor(-10000, -200), Is.EqualTo(0));
    }

    [Test]
    public void TorqueCurveChangesPartialLoadWithoutChangingFullLoad()
    {
        var lower = MguSoundDynamics.Default; lower.torqueResponse = .5f;
        var higher = MguSoundDynamics.Default; higher.torqueResponse = 2;
        Assert.That(Rms(DynamicSound(100, lower)), Is.GreaterThan(Rms(DynamicSound(100, MguSoundDynamics.Default))));
        Assert.That(Rms(DynamicSound(100, higher)), Is.LessThan(Rms(DynamicSound(100, MguSoundDynamics.Default))));
        CollectionAssert.AreEqual(DynamicSound(400, lower), DynamicSound(400, higher));
    }

    [Test]
    public void InvalidDynamicsAreBoundedAndMaximumGainIsFinite()
    {
        var dynamics = new MguSoundDynamics { powerVolume = float.NaN, regenVolume = 100, torqueResponse = -1 }.Normalized;
        Assert.That(dynamics.powerVolume, Is.EqualTo(1));
        Assert.That(dynamics.regenVolume, Is.EqualTo(2));
        Assert.That(dynamics.torqueResponse, Is.EqualTo(.25));
        foreach (float value in DynamicSound(-400, dynamics))
            Assert.That(float.IsNaN(value) || float.IsInfinity(value) || Math.Abs(value) >= 1, Is.False);
    }

}
