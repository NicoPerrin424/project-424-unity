using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424CarAudioFadeTests
{
    static void Render(Drive424CarAudioFilter filter, float[] data) => typeof(Drive424CarAudioFilter)
        .GetMethod("OnAudioFilterRead", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(filter, new object[] { data, 2 });
    [Test] public void OutputGainMatchesOpacityWithoutCompoundingOrChangingPlaybackSettings()
    {
        var car = new GameObject("Audio fade car");
        try {
            var audio = car.AddComponent<AudioSource>(); audio.playOnAwake = false;
            audio.volume = .6f; audio.pitch = 1.2f; audio.spatialBlend = 1; audio.mute = true;
            var second = car.AddComponent<AudioSource>(); second.playOnAwake = false;
            using var fade = new Drive424CarAudioFade(car);
            Assert.That(car.GetComponents<Drive424CarAudioFilter>().Length, Is.EqualTo(1), "A host must not apply the same gain twice");
            var filter = car.GetComponent<Drive424CarAudioFilter>();
            foreach (float gain in new[] { .5f, .5f, 0, .25f, 1 }) {
                fade.SetGain(gain);
                var samples = new[] { 1f, -.5f, .25f, -.125f }; Render(filter, samples);
                Assert.That(samples, Is.EqualTo(new[] { gain, -.5f * gain, .25f * gain, -.125f * gain }));
                Assert.That(audio.volume, Is.EqualTo(.6f)); Assert.That(audio.pitch, Is.EqualTo(1.2f));
                Assert.That(audio.spatialBlend, Is.EqualTo(1)); Assert.That(audio.mute, Is.True);
                Assert.That(audio.isPlaying, Is.False, "Overlap does not start or restart sources");
            }
            fade.Dispose(); Assert.That(car.GetComponents<Drive424CarAudioFilter>(), Is.Empty);
        } finally { Object.DestroyImmediate(car); }
    }
    [Test] public void NewlyGeneratedMotorVoicesReceiveTheCurrentGainThroughTheirPublicSourceReference()
    {
        var car = new GameObject("Motor voice host"); car.SetActive(false);
        try {
            car.AddComponent<Rigidbody>(); var vehicle = car.AddComponent<Perrinn424CarController>(); vehicle.enabled = false;
            var motor = car.AddComponent<MGUAudioUpdater>(); motor.enabled = false;
            using var fade = new Drive424CarAudioFade(car); fade.SetGain(.25f);
            var generated = new GameObject("Regenerated motor"); generated.transform.SetParent(car.transform);
            motor.frontMGU.generatedSource = generated.AddComponent<AudioSource>();
            fade.SetGain(.25f);
            var filter = generated.GetComponent<Drive424CarAudioFilter>(); Assert.That(filter, Is.Not.Null);
            var samples = new[] { .4f, -.8f }; Render(filter, samples);
            Assert.That(samples, Is.EqualTo(new[] { .1f, -.2f }));
        } finally { Object.DestroyImmediate(car); }
    }
}
