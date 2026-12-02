using System;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424CarOverlapTests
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
            using var overlap = new Drive424CarOverlap(a, b); var direction = new Vector3(x, y, z);
            foreach (float gap in new[] { 2f, 1f, .1f, .001f, 0f }) {
                bot.transform.position = direction * (2 + gap);
                Assert.That(overlap.Opacity, Is.EqualTo(1).Within(.0001f), "Separated/touching cars remain solid");
            }
            float previous = 1;
            for (int step = 0; step <= 40; step++) {
                float depth = step * .01f; bot.transform.position = direction * (2 - depth);
                float opacity = overlap.Opacity;
                Assert.That(opacity, Is.LessThanOrEqualTo(previous + .0001f)); previous = opacity;
                if (depth >= Drive424CarOverlap.InvisiblePenetration) Assert.That(opacity, Is.Zero.Within(.0001f));
            }
            bot.transform.position = direction * (2 - Drive424CarOverlap.InvisiblePenetration / 2);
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
            using var overlap = new Drive424CarOverlap(a, b);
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


}
