using System;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424BotOverlapTests
{
    [TestCase(1, 0, 0)] [TestCase(-1, 0, 0)] [TestCase(0, 0, 1)]
    [TestCase(0, 0, -1)] [TestCase(0, 1, 0)]
    public void CloseCarsStaySolidAndFadeOnlyAfterActualOverlap(float x, float y, float z)
    {
        var owner = new GameObject("Owner hull"); var bot = new GameObject("Bot hull");
        try {
            var a = owner.AddComponent<BoxCollider>(); a.size = Vector3.one * 2;
            var b = bot.AddComponent<BoxCollider>(); b.size = Vector3.one * 2;
            // LOD suspension must not prevent the visual overlap query.
            a.enabled = false; b.enabled = false;
            using var overlap = new Drive424BotOverlap(a, b); var direction = new Vector3(x, y, z);
            foreach (float gap in new[] { 2f, 1f, .1f, .001f, 0f }) {
                bot.transform.position = direction * (2 + gap);
                Assert.That(overlap.Opacity, Is.EqualTo(1).Within(.0001f), "Separated/touching cars remain solid");
            }
            float previous = 1;
            for (int step = 0; step <= 40; step++) {
                float depth = step * .01f; bot.transform.position = direction * (2 - depth);
                float opacity = overlap.Opacity;
                Assert.That(opacity, Is.LessThanOrEqualTo(previous + .0001f)); previous = opacity;
                if (depth >= Drive424BotOverlap.InvisiblePenetration) Assert.That(opacity, Is.Zero.Within(.0001f));
            }
            bot.transform.position = direction * (2 - Drive424BotOverlap.InvisiblePenetration / 2);
            Assert.That(overlap.Opacity, Is.EqualTo(.5f).Within(.0001f));
            bot.transform.position = direction * 2.01f;
            Assert.That(overlap.Opacity, Is.EqualTo(1), "Clearing the hull restores full opacity immediately");
            Assert.That(a.enabled || b.enabled, Is.False, "Visibility queries never re-enable suspended car colliders");
        } finally { Object.DestroyImmediate(bot); Object.DestroyImmediate(owner); }
    }

    [TestCase(0f)] [TestCase(45f)] [TestCase(90f)] [TestCase(137f)]
    public void ActualColliderVolumesAvoidFalseOverlapAroundBendsAndAtOtherElevations(float heading)
    {
        var owner = new GameObject("Owner hull"); var bot = new GameObject("Bot hull");
        try {
            var a = owner.AddComponent<BoxCollider>(); a.size = new Vector3(2, 1, 5.5f);
            var b = bot.AddComponent<BoxCollider>(); b.size = a.size;
            owner.transform.SetPositionAndRotation(new Vector3(100, 20, -200), Quaternion.Euler(10, heading, 5));
            bot.transform.rotation = owner.transform.rotation;
            using var overlap = new Drive424BotOverlap(a, b);
            bot.transform.position = owner.transform.position + owner.transform.right * 2.01f;
            Assert.That(overlap.Opacity, Is.EqualTo(1), "Parallel cars remain solid even when world bounds overlap");
            bot.transform.position = owner.transform.position + owner.transform.right * 1.9f;
            Assert.That(overlap.Opacity, Is.EqualTo(.5f).Within(.001f));
            bot.transform.position = owner.transform.position;
            Assert.That(overlap.Opacity, Is.Zero);
            bot.transform.position = owner.transform.position + owner.transform.up * 5;
            Assert.That(overlap.Opacity, Is.EqualTo(1), "A car on another elevation remains solid");
        } finally { Object.DestroyImmediate(bot); Object.DestroyImmediate(owner); }
    }

    [Test] public void OnlyUnobservedReplayBotsFadeAndPausedReplaySourcesDoNotHideTraffic()
    {
        var ownerRoot = new GameObject("Owner"); ownerRoot.SetActive(false);
        var remoteRoot = new GameObject("Remote"); remoteRoot.SetActive(false);
        var original = new Material(Shader.Find("Standard"));
        using var peer = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
        try {
            ownerRoot.AddComponent<Rigidbody>(); var owner = ownerRoot.AddComponent<Perrinn424CarController>();
            ownerRoot.AddComponent<Perrinn424CollisionPenalty>().bodyCollider = ownerRoot.AddComponent<BoxCollider>();
            remoteRoot.AddComponent<Rigidbody>(); var remote = remoteRoot.AddComponent<Perrinn424CarController>();
            remoteRoot.AddComponent<Perrinn424CollisionPenalty>().bodyCollider = remoteRoot.AddComponent<BoxCollider>();
            var renderer = remoteRoot.AddComponent<MeshRenderer>(); renderer.sharedMaterial = original;
            var input = remoteRoot.AddComponent<Drive424PairInput>(); input.Owner = owner; input.Client = peer;
            using var detail = new Drive424CloneDetail(remote, input);
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(Drive424CloneDetail).GetField("presentationValid", hidden).SetValue(detail, true);
            void bot(bool value) => typeof(Drive424PairClient).GetField("<Latest>k__BackingField", hidden)
                .SetValue(peer, new Drive424PairProtocol.State { replayBot = value });
            bot(false); detail.SetRendering(true);
            Assert.That(renderer.sharedMaterial, Is.SameAs(original), "Human peers keep their normal appearance");
            bot(true); detail.SetRendering(true);
            Assert.That(renderer.sharedMaterial, Is.Not.SameAs(original));
            Assert.That(renderer.forceRenderingOff, Is.True, "An overlapping bot is invisible");
            detail.CameraObserved = true; detail.SetRendering(true);
            Assert.That(renderer.sharedMaterial, Is.SameAs(original), "Never fade the selected camera car");
            detail.CameraObserved = false; owner.paused = true; detail.SetRendering(true);
            Assert.That(renderer.sharedMaterial, Is.SameAs(original), "A parked replay source must not affect traffic");
            owner.paused = false; remote.transform.position = Vector3.right * 20; detail.SetRendering(true);
            Assert.That(renderer.sharedMaterial, Is.SameAs(original), "Clearing the owner restores the original materials");
        } finally { Object.DestroyImmediate(remoteRoot); Object.DestroyImmediate(ownerRoot); Object.DestroyImmediate(original); }
    }
}
