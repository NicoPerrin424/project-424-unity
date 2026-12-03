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
            foreach (float gap in new[] { -.1f, 0f, .01f, .5f, 1f, 1.5f, 2.3f, 2.499f, 2.5f }) {
                bot.transform.position = direction * (2 + gap);
                Assert.That(overlap.Opacity, Is.Zero.Within(.0001f), "A hidden car needs 2.5 metres of body clearance");
            }
            bot.transform.position = direction * 4.6f;
            Assert.That(overlap.Opacity, Is.EqualTo(.5f).Within(.0001f), "The existing 20 cm easing starts after 2.5 metres");
            bot.transform.position = direction * 4.4f;
            Assert.That(overlap.Opacity, Is.Zero, "Returning inside the clearance during fade-in hides the car again");
            bot.transform.position = direction * 4.71f;
            Assert.That(overlap.Opacity, Is.EqualTo(1));
            bot.transform.position = direction * 2.01f;
            Assert.That(overlap.Opacity, Is.EqualTo(1), "A fully restored car stays solid until another overlap");
            Assert.That(a.enabled || b.enabled, Is.False, "Visibility queries never re-enable suspended car colliders");
        } finally { Object.DestroyImmediate(bot); Object.DestroyImmediate(owner); }
    }

    [TestCase(0f)] [TestCase(45f)] [TestCase(137f)]
    public void ClearanceUsesWorldMetresAlongRotatedEdgesAndCorners(float heading)
    {
        var owner = new GameObject("Owner hull"); var other = new GameObject("Other hull");
        try {
            var a = owner.AddComponent<BoxCollider>(); a.size = Vector3.one * 2;
            var b = other.AddComponent<BoxCollider>(); b.size = a.size;
            owner.transform.SetPositionAndRotation(new Vector3(100, 20, -200), Quaternion.Euler(10, heading, 5));
            owner.transform.localScale = other.transform.localScale = new Vector3(1.5f, .5f, 2);
            other.transform.rotation = owner.transform.rotation;
            a.enabled = b.enabled = false;
            using var overlap = new Drive424CarOverlap(a, b);
            other.transform.position = owner.transform.position;
            Assert.That(overlap.Opacity, Is.Zero);
            var diagonal = (owner.transform.right + owner.transform.forward).normalized;
            var corner = owner.transform.right * 3 + owner.transform.forward * 4;
            foreach (float gap in new[] { .1f, .7f, 1.5f, 2.3f, 2.5f, 2.55f, 2.6f, 2.65f, 2.71f }) {
                other.transform.position = owner.transform.position + corner + diagonal * gap;
                float expected = Mathf.SmoothStep(0, 1, (gap - 2.5f) / .2f);
                Assert.That(overlap.Opacity, Is.EqualTo(expected).Within(.002f), "Corner clearance=" + gap);
            }
        } finally { Object.DestroyImmediate(other); Object.DestroyImmediate(owner); }
    }

    [Test] public void PartialOverlapCanClearWithoutLatchingTheHiddenState()
    {
        var owner = new GameObject("Owner hull"); var other = new GameObject("Other hull");
        try {
            var a = owner.AddComponent<BoxCollider>(); a.size = Vector3.one * 2;
            var b = other.AddComponent<BoxCollider>(); b.size = a.size;
            using var overlap = new Drive424CarOverlap(a, b);
            other.transform.position = Vector3.right * 1.9f;
            Assert.That(overlap.Opacity, Is.EqualTo(.5f).Within(.0001f));
            other.transform.position = Vector3.right * 2.01f;
            Assert.That(overlap.Opacity, Is.EqualTo(1));
        } finally { Object.DestroyImmediate(other); Object.DestroyImmediate(owner); }
    }

    [TestCase(-45f)] [TestCase(30f)] [TestCase(90f)]
    public void IndependentlyTurningCarUsesBodyClearanceInsteadOfCentreDistance(float heading)
    {
        var owner = new GameObject("Owner hull"); var other = new GameObject("Turning hull");
        try {
            var a = owner.AddComponent<BoxCollider>(); a.size = Vector3.one * 2;
            var b = other.AddComponent<BoxCollider>(); b.size = a.size;
            other.transform.rotation = Quaternion.Euler(0, heading, 0);
            using var overlap = new Drive424CarOverlap(a, b);
            Assert.That(overlap.Opacity, Is.Zero);
            float extent = Mathf.Abs(other.transform.right.x) + Mathf.Abs(other.transform.forward.x);
            foreach (float gap in new[] { .5f, 1.5f, 2.3f, 2.5f, 2.6f, 2.71f }) {
                other.transform.position = new Vector3(1 + extent + gap, 0, .1f);
                Assert.That(overlap.Opacity, Is.EqualTo(Mathf.SmoothStep(0, 1, (gap - 2.5f) / .2f)).Within(.002f));
            }
        } finally { Object.DestroyImmediate(other); Object.DestroyImmediate(owner); }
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
