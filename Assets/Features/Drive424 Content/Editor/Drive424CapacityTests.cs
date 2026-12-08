using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class Drive424CapacityTests
{
    [Test]
    public void LastSeatCanJoinAndReceiveSignedMotionButAnEleventhCannot()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            version = 1, protocol = "D4S1", accountUid = "synthetic", sessionId = new string('a', 32),
            leaseId = new string('b', 32), slot = 9, host = "34.153.161.55", port = 42486,
            trackId = "silverstone", issuedAt = now, expiresAt = now + 60000
        };
        Assert.That(admission.Valid, Is.True);
        admission.slot = 10; Assert.That(admission.Valid, Is.False);
        byte[] key = new byte[32];
        var state = new Drive424PairProtocol.State { sequence = 1, slot = 9, timed = true,
            rotation = Quaternion.identity, simulationRate = 1 };
        byte[] sample = Drive424PairProtocol.Encode(state, Array.Empty<byte>(), key, 1);
        byte[] reply = new byte[120 + 24 + 32];
        Array.Copy(sample, reply, 120); reply[2] = 83; Drive424PairProtocol.Sign(reply, key);
        Assert.That(Drive424PairProtocol.Decode(reply, key, 0, out var decoded, true), Is.True);
        Assert.That(decoded.slot, Is.EqualTo(9));
        Assert.That(Drive424PairProtocol.Decode(reply, key, 9, out _, true), Is.False);
        reply[44] = 10; Drive424PairProtocol.Sign(reply, key);
        Assert.That(Drive424PairProtocol.Decode(reply, key, 0, out _, true), Is.False);
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void SelectionRetainsNineOpponentsOnTheSameSide(int direction)
    {
        var selection = new Drive424TrafficSelection();
        for (int i = 1; i <= 9; i++) selection.Consider(new Drive424TrafficEntry { Id = "peer-" + i, Gap = i * direction });
        selection.Complete();
        Assert.That(selection.Rows.Count(row => row.HasValue), Is.EqualTo(9));
        Assert.That(selection.Rows.Select(row => row.Value.Id).Distinct().Count(), Is.EqualTo(9));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NineRowsAndRaceCuesFitInTheMountedPanel(bool racing)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        var owner = new GameObject("Synthetic driver");
        var mount = new GameObject("Synthetic traffic mount", typeof(RectTransform));
        var peers = new GameObject[9];
        var display = owner.AddComponent<Drive424TrafficDisplay>();
        try {
            display.Initialize(owner.transform, "You");
            typeof(Drive424TrafficDisplay).GetMethod("SetDesktopPresentation", hidden).Invoke(display, new object[] { mount.transform });
            for (int i = 0; i < peers.Length; i++) {
                peers[i] = new GameObject("Opponent " + i);
                display.Register("peer-" + i, peers[i].transform,
                    new Drive424TrafficDriver { displayName = "Driver " + (i + 1) }, () => true);
            }
            if (racing) display.ShowRace("Start in 5 s", 3, false);
            typeof(Drive424TrafficDisplay).GetMethod("Update", hidden).Invoke(display, null);
            var rows = (GameObject[])typeof(Drive424TrafficDisplay).GetField("rows", hidden).GetValue(display);
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(9));
            float previousBottom = 0;
            foreach (var row in rows) {
                var rect = (RectTransform)row.transform;
                float top = -rect.anchoredPosition.y;
                Assert.That(top, Is.GreaterThanOrEqualTo(previousBottom));
                previousBottom = top + rect.rect.height;
                Assert.That(previousBottom, Is.LessThanOrEqualTo((int)typeof(Drive424TrafficDisplay).GetField("PanelHeight", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue()));
            }
        } finally {
            var canvas = (Canvas)typeof(Drive424TrafficDisplay).GetField("canvas", hidden).GetValue(display);
            if (canvas) Object.DestroyImmediate(canvas.gameObject);
            foreach (var peer in peers) if (peer) Object.DestroyImmediate(peer);
            Object.DestroyImmediate(owner); Object.DestroyImmediate(mount);
        }
    }
}
