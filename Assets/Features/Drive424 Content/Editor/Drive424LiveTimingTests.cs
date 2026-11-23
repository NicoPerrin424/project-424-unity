using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using VehiclePhysics.Timing;
using Perrinn.Drive424;

public sealed class Drive424LiveTimingTests
{
    static readonly byte[] Ticket = new byte[512], Key = new byte[32];
    static string Body(byte[] packet)
    {
        Assert.That(packet, Is.Not.Null);
        Assert.That(packet.Length, Is.LessThanOrEqualTo(1024));
        Assert.That(Drive424PairProtocol.Verify(packet, Key), Is.True);
        int length = packet[6] | packet[7] << 8;
        Assert.That(length, Is.EqualTo(Ticket.Length));
        return Encoding.UTF8.GetString(packet, 8 + length, packet.Length - 8 - length - 32);
    }
    static void Contains(string body, string fields) => Assert.That(body, Does.Contain(fields));

    [Test]
    public void AuthenticatedSummaryUsesIndependentSequenceAndBoundedNoCatchUpCadence()
    {
        var timing = new Drive424LiveTiming();
        timing.Begin(true); timing.Observe(1234.6, true);
        byte[] packet = timing.Packet(100, 9, Ticket, Key);
        Assert.That(Encoding.ASCII.GetString(packet, 0, 4), Is.EqualTo("D4S1"));
        Assert.That(packet[4], Is.EqualTo(7)); Assert.That(packet[5], Is.EqualTo(9));
        Contains(Body(packet), "\"elapsedMs\":1235,\"valid\":true");
        Assert.That(timing.Packet(101, 9, Ticket, Key), Is.Null);
        Contains(Body(timing.Packet(200, 9, Ticket, Key)), "\"seq\":2");
        Assert.That(timing.Packet(200, 9, Ticket, Key), Is.Null);
        packet[8] ^= 1;
        Assert.That(Drive424PairProtocol.Verify(packet, Key), Is.False);
    }

    [Test]
    public void BestSurvivesInvalidSlowerMissedAndResetLapsButNewLeaseStartsEmpty()
    {
        var timing = new Drive424LiveTiming();
        var frames = new List<string>();
        Action<double> sample = now => frames.Add(Convert.ToBase64String(timing.Packet(now, 0, Ticket, Key)));
        timing.Begin(false); timing.Observe(4000, true); sample(0);
        timing.Complete(50000, true); timing.Begin(true); timing.Observe(10, true); sample(2);
        Contains(Body(Convert.FromBase64String(frames[1])), "\"lastValid\":false,\"bestMs\":null");
        timing.Complete(90123, true); timing.Begin(true); sample(4);
        timing.Observe(100, false); timing.Observe(200, true); timing.Complete(80000, true);
        timing.Begin(true); sample(6);
        Contains(Body(Convert.FromBase64String(frames[3])), "\"lastValid\":false,\"bestMs\":90123");
        timing.Complete(95000, true); timing.Begin(true);
        timing.Complete(88000, true); timing.Begin(true); sample(8);
        Contains(Body(Convert.FromBase64String(frames[4])), "\"completed\":5");
        Contains(Body(Convert.FromBase64String(frames[4])), "\"bestMs\":88000");
        timing.Observe(1000, true); timing.Observe(0, true); timing.Complete(10000, true);
        timing.Begin(true); timing.Unavailable(); sample(10);
        Contains(Body(Convert.FromBase64String(frames[5])), "\"elapsedMs\":null,\"valid\":null");
        Contains(Body(Convert.FromBase64String(frames[5])), "\"bestMs\":88000");
        Contains(Body(new Drive424LiveTiming().Packet(0, 0, Ticket, Key)), "\"completed\":0");
        string fixture = Environment.GetEnvironmentVariable("DRIVE424_LIVE_TIMING_FIXTURE");
        if (!string.IsNullOrEmpty(fixture)) File.WriteAllLines(fixture, frames);
    }

    [TestCase(double.NaN)] [TestCase(double.PositiveInfinity)] [TestCase(1800001)]
    public void UnrepresentableElapsedStopsUntilNewLease(double value)
    {
        var timing = new Drive424LiveTiming(); timing.Begin(true); timing.Observe(value, true);
        Assert.That(timing.Packet(0, 0, Ticket, Key), Is.Null);
        timing.Begin(true); timing.Observe(1, true);
        Assert.That(timing.Packet(10, 0, Ticket, Key), Is.Null);
    }

    [Test]
    public void CounterCeilingsStopInsteadOfWrappingOrFabricating()
    {
        var timing = new Drive424LiveTiming();
        for (int i = 0; i < Drive424LiveTiming.MaximumCompleted; i++) {
            timing.Begin(true); timing.Complete(1000, true);
        }
        Contains(Body(timing.Packet(0, 0, Ticket, Key)), "\"completed\":28800");
        timing.Begin(true);
        Assert.That(timing.Packet(2, 0, Ticket, Key), Is.Null);
    }

    [Test]
    public void TimerEventsProduceBestAndDisposalReleasesHandlers()
    {
        var go = new GameObject("Live timing fixture");
        var source = new Drive424LiveTimingSource();
        try {
            var timer = go.AddComponent<LapTimer>();
            source.Observe(null);
            timer.onBeginLap?.Invoke();
            timer.onLap?.Invoke(90.123f, true, new float[0], new bool[0]);
            timer.onBeginLap?.Invoke();
            Contains(Body(source.Summary.Packet(0, 0, Ticket, Key)), "\"bestMs\":90123");
            source.Dispose();
            timer.onLap?.Invoke(80, true, new float[0], new bool[0]);
            Contains(Body(source.Summary.Packet(2, 0, Ticket, Key)), "\"completed\":1");
        } finally { source.Dispose(); UnityEngine.Object.DestroyImmediate(go); }
    }
}
