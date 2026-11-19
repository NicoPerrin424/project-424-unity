using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine.UI;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using UnityEngine;

public sealed class Drive424TrafficTests
{
    [Test] public void SignsAndFinishLineWrappingDescribeNearbyTraffic() {
        Assert.That(Drive424TrafficTrace.Gap(20, 21, 100), Is.EqualTo(-1));
        Assert.That(Drive424TrafficTrace.Gap(20, 18, 100), Is.EqualTo(2));
        Assert.That(Drive424TrafficTrace.Gap(99, 1, 100), Is.EqualTo(-2));
        Assert.That(Drive424TrafficTrace.Gap(1, 99, 100), Is.EqualTo(2));
        Assert.That(Drive424TrafficTrace.FormatGap(-.01f), Is.EqualTo("0.0 s"));
        Assert.That(Drive424TrafficTrace.FormatGap(-1), Is.EqualTo("−1.0 s"));
        Assert.That(Drive424TrafficTrace.FormatGap(2), Is.EqualTo("+2.0 s"));
    }
    [Test] public void FourRowsSelectTwoNearestOnEachSideRegardlessOfRegistrationOrder() {
        var selection = new Drive424TrafficSelection();
        foreach (float gap in new[] { 20f, -12, 2, -1, -3, 5, -6 })
            selection.Consider(new Drive424TrafficEntry { Gap = gap });
        Assert.That(selection.Rows[0].Value.Gap, Is.EqualTo(-3));
        Assert.That(selection.Rows[1].Value.Gap, Is.EqualTo(-1));
        Assert.That(selection.Rows[2].Value.Gap, Is.EqualTo(2));
        Assert.That(selection.Rows[3].Value.Gap, Is.EqualTo(5));
        selection.Clear(); Assert.That(selection.Rows, Is.All.Null);
    }
    [Test] public void ProjectionUsesMeasuredTimingRejectsOffTrackAndSeparatesBridgeHeights() {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 1; lap.lapTime = 12;
            lap.samples = new List<Sample> {
                new Sample { position = new Vector3(0, 0, 0) }, new Sample { position = new Vector3(10, 0, 0) },
                new Sample { position = new Vector3(10, 8, 0) }, new Sample { position = new Vector3(0, 8, 0) }
            };
            lap.sampleTimes = new List<float> { 0, 2, 6, 10 };
            var trace = new Drive424TrafficTrace(lap);
            Assert.That(trace.TryTime(new Vector3(5, 0, 0), out float low), Is.True); Assert.That(low, Is.EqualTo(1).Within(.001));
            Assert.That(trace.TryTime(new Vector3(5, 8, 0), out float high), Is.True); Assert.That(high, Is.EqualTo(8).Within(.001));
            Assert.That(trace.TryTime(new Vector3(500, 0, 0), out _), Is.False);
            Assert.That(trace.TryTime(new Vector3(float.NaN, 0, 0), out _), Is.False);
        } finally { UnityEngine.Object.DestroyImmediate(lap); }
    }
    [Test] public void UnknownGapsKeepDriversAndRecoverMeasuredSelection() {
        var selection = new Drive424TrafficSelection();
        selection.Consider(new Drive424TrafficEntry { Id = "ahead", Gap = -2 });
        selection.Consider(new Drive424TrafficEntry { Id = "behind", Gap = 3 });
        selection.Complete();
        selection.Clear();
        selection.Consider(new Drive424TrafficEntry { Id = "behind", Gap = float.NaN });
        selection.Consider(new Drive424TrafficEntry { Id = "ahead", Gap = float.NaN });
        selection.Complete();
        Assert.That(selection.Rows[1].Value.Id, Is.EqualTo("ahead"));
        Assert.That(selection.Rows[2].Value.Id, Is.EqualTo("behind"));
        Assert.That(selection.Rows.Where(row => row.HasValue).All(row => float.IsNaN(row.Value.Gap)), Is.True);
        selection.Clear();
        selection.Consider(new Drive424TrafficEntry { Id = "ahead", Gap = 4 });
        selection.Consider(new Drive424TrafficEntry { Id = "behind", Gap = -1 });
        selection.Complete();
        Assert.That(selection.Rows[1].Value.Id, Is.EqualTo("behind"));
        Assert.That(selection.Rows[2].Value.Id, Is.EqualTo("ahead"));
        selection.Clear(); selection.Complete();
        Assert.That(selection.Rows, Is.All.Null);
    }
    [Test] public void UnknownNewDriversFillFreeRowsWithoutDisplacingMeasuredCars() {
        var selection = new Drive424TrafficSelection();
        selection.Consider(new Drive424TrafficEntry { Id = "unknown", Gap = float.NaN });
        selection.Consider(new Drive424TrafficEntry { Id = "ahead", Gap = -2 });
        selection.Consider(new Drive424TrafficEntry { Id = "behind", Gap = 3 });
        selection.Complete();
        Assert.That(selection.Rows[1].Value.Id, Is.EqualTo("ahead"));
        Assert.That(selection.Rows[2].Value.Id, Is.EqualTo("behind"));
        Assert.That(selection.Rows.Count(row => row.HasValue), Is.EqualTo(3));
    }
    static RecordedLap SquareLap() {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        lap.frequency = 1; lap.lapTime = 80;
        lap.samples = new List<Sample> {
            new Sample { position = Vector3.zero }, new Sample { position = new Vector3(20, 0, 0) },
            new Sample { position = new Vector3(20, 0, 20) }, new Sample { position = new Vector3(0, 0, 20) }
        };
        lap.sampleTimes = new List<float> { 0, 20, 40, 60 };
        return lap;
    }
    [Test] public void ProjectionAllowsWiderLinesButRejectsDistantAndAmbiguousPositions() {
        var lap = SquareLap();
        try {
            var trace = new Drive424TrafficTrace(lap);
            Assert.That(trace.TryTime(new Vector3(10, 0, -14.9f), out float time), Is.True);
            Assert.That(time, Is.EqualTo(10).Within(.001));
            Assert.That(trace.TryTime(new Vector3(10, 0, -15.1f), out _), Is.False);
            Assert.That(trace.TryTime(new Vector3(10, 0, 10), out _), Is.False, "Equidistant different lap sections remain ambiguous.");
        } finally { UnityEngine.Object.DestroyImmediate(lap); }
    }
    [Test] public void WiderProjectionSearchIncludesMidpointsThreeCellsAway() {
        var lap = SquareLap();
        try {
            lap.samples[0] = new Sample { position = new Vector3(24.8f, 0, 0) };
            lap.samples[1] = new Sample { position = new Vector3(44.7f, 0, 0) };
            lap.samples[2] = new Sample { position = new Vector3(100, 0, 100) };
            lap.samples[3] = new Sample { position = new Vector3(120, 0, 100) };
            Assert.That(new Drive424TrafficTrace(lap).TryTime(new Vector3(9.9f, 0, 0), out _), Is.True);
        } finally { UnityEngine.Object.DestroyImmediate(lap); }
    }
    [Test] public void ProjectionStillStopsAtCandidateBudget() {
        var lap = SquareLap();
        try {
            lap.samples.Clear(); lap.sampleTimes.Clear(); lap.lapTime = 1000;
            for (int i = 0; i < 514; i++) {
                lap.samples.Add(new Sample { position = new Vector3(i * .01f, 0, 0) });
                lap.sampleTimes.Add(i);
            }
            Assert.That(new Drive424TrafficTrace(lap).TryTime(Vector3.zero, out _), Is.False);
        } finally { UnityEngine.Object.DestroyImmediate(lap); }
    }
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Field<T>(Drive424TrafficDisplay display, string name) =>
        (T)typeof(Drive424TrafficDisplay).GetField(name, Hidden).GetValue(display);
    static void Refresh(Drive424TrafficDisplay display, bool projection) {
        typeof(Drive424TrafficDisplay).GetField("nextRefresh", Hidden).SetValue(display, projection ? 0f : float.PositiveInfinity);
        if(projection) {
            typeof(Drive424TrafficDisplay).GetField("nextGapRefresh",Hidden).SetValue(display,0d);
            typeof(Drive424TrafficDisplay).GetMethod("RefreshGaps",Hidden).Invoke(display,new object[]{Drive424PairClient.Now});
        }
        typeof(Drive424TrafficDisplay).GetMethod("Update", Hidden).Invoke(display, null);
    }
    [Test] public void ThreeCarDisplayKeepsRowsThroughProjectionFailureAndShortPacketGaps() {
        var owner = new GameObject("Traffic test owner"); owner.SetActive(false);
        var ahead = new GameObject("Ahead"); var behind = new GameObject("Behind");
        var lap = SquareLap();
        var display = owner.AddComponent<Drive424TrafficDisplay>();
        float oldScale = Time.timeScale;
        bool fresh = true;
        try {
            Time.timeScale = 1;
            var autopilot = owner.AddComponent<Autopilot>(); autopilot.recordedLap = lap;
            display.Initialize(owner.transform);
            owner.transform.position = new Vector3(5, 0, 0);
            ahead.transform.position = new Vector3(10, 0, 0);
            behind.transform.position = new Vector3(0, 0, 5);
            display.Register("ahead", ahead.transform, new Drive424TrafficDriver { displayName = "Ahead" }, () => fresh);
            display.Register("behind", behind.transform, new Drive424TrafficDriver { displayName = "Behind" }, () => true);
            Refresh(display, true);
            var rows = Field<GameObject[]>(display, "rows");
            var gaps = Field<Text[]>(display, "gaps");
            var panel = Field<RectTransform>(display, "panel");
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(2));
            Assert.That(gaps[1].text, Is.EqualTo("−5.0 s"));
            foreach(string countdown in new[]{"Next race in 4 min","Grid in 60 s","Start in 5 s","Go"}) {
                display.ShowRace(countdown,3,false);Refresh(display,true);
                Assert.That(rows.Count(row=>row.activeSelf),Is.EqualTo(2),"Countdown must preserve the driver list");
                Assert.That(gaps[1].text,Is.EqualTo("−5.0 s"));
                var raceRect=Field<GameObject>(display,"racePanel").GetComponent<RectTransform>();
                Assert.That(raceRect.anchoredPosition.y-raceRect.rect.height,Is.GreaterThanOrEqualTo(rows[1].GetComponent<RectTransform>().anchoredPosition.y));
            }
            display.ShowRace(null,0,false);Refresh(display,true);
            ahead.transform.position = new Vector3(1000, 0, 0);
            Refresh(display, true);
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(2));
            Assert.That(gaps[1].text, Is.EqualTo("—"));
            owner.transform.position = new Vector3(1000, 0, 1000);
            Refresh(display, true);
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(2));
            Assert.That(gaps[2].text, Is.EqualTo("—"));
            owner.transform.position = new Vector3(5, 0, 0);
            ahead.transform.position = new Vector3(10, 0, 0);
            Refresh(display, true);
            fresh = false; Refresh(display, false);
            Assert.That(panel.gameObject.activeSelf, Is.True);
            Assert.That(rows[1].activeSelf, Is.True);
            Assert.That(gaps[1].text, Is.EqualTo("…"));
            Assert.That(Field<Text>(display, "status").text, Is.EqualTo("Waiting for updates"));
            fresh = true; Refresh(display, false);
            Assert.That(gaps[1].text, Is.EqualTo("—"), "An old numeric gap must not reappear before projection refresh.");
            Refresh(display, true);
            Assert.That(gaps[1].text, Is.EqualTo("−5.0 s"));
            Time.timeScale = 0; Refresh(display, false);
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Time.timeScale = 1; Refresh(display, false);
            Assert.That(panel.gameObject.activeSelf, Is.True);
            display.Remove("ahead"); Refresh(display, false);
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(1));
            display.Remove("behind"); Refresh(display, false);
            Assert.That(panel.gameObject.activeSelf, Is.False);
        } finally {
            Time.timeScale = oldScale;
            var canvas = Field<Canvas>(display, "canvas");
            if (canvas) UnityEngine.Object.DestroyImmediate(canvas.gameObject);
            UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(ahead);
            UnityEngine.Object.DestroyImmediate(behind); UnityEngine.Object.DestroyImmediate(lap);
        }
    }
    [Test] public void AvatarUrlsAndEncodedDimensionsAreBoundedBeforeImageDecoding() {
        Assert.That(Drive424TrafficDisplay.SafeAvatar("https://storage.googleapis.com/project/photo.png"), Is.True);
        foreach (var url in new[] { "http://storage.googleapis.com/a", "https://localhost/a", "https://storage.googleapis.com.evil.test/a", "https://user@storage.googleapis.com/a", "file:///a" })
            Assert.That(Drive424TrafficDisplay.SafeAvatar(url), Is.False);
        var png = new byte[24]; png[0] = 137; png[1] = 80; png[2] = 78; png[3] = 71; png[19] = 64; png[23] = 64;
        Assert.That(Drive424TrafficDisplay.SmallImage(png), Is.True);
        png[16] = 1; Assert.That(Drive424TrafficDisplay.SmallImage(png), Is.False);
        Assert.That(Drive424TrafficDisplay.Initials("Alex Driver"), Is.EqualTo("AD"));
    }
    [Test] public void AvailabilityIconsAccumulateAndClearWithoutCoveringNamesOrGap()
    {
        var owner=new GameObject("Indicator owner");owner.SetActive(false);
        var remote=new GameObject("Indicator remote");remote.SetActive(false);
        var display=owner.AddComponent<Drive424TrafficDisplay>();
        try {
            remote.AddComponent<Rigidbody>();var input=remote.AddComponent<Drive424PairInput>();
            var gate=remote.AddComponent<Drive424PairCollisions>();
            typeof(Drive424PairCollisions).GetField("<IsColliding>k__BackingField",Hidden).SetValue(gate,true);
            display.Initialize(owner.transform);
            display.Register("peer",remote.transform,new Drive424TrafficDriver{displayName="A very long driver name that must not overlap indicators"},()=>true);
            Refresh(display,true);
            var rows=Field<GameObject[]>(display,"rows");int slot=Array.FindIndex(rows,row=>row.activeSelf);
            var icons=Field<Drive424TrafficStatusIcon[][]>(display,"indicators")[slot];
            Assert.That(icons.All(icon=>icon.canvasRenderer!=null),Is.True,"Every status graphic must have a CanvasRenderer");
            Assert.That(icons.All(icon=>!icon.enabled),Is.True,"No indicators when all capabilities are available");
            typeof(Drive424PairCollisions).GetField("<IsColliding>k__BackingField",Hidden).SetValue(gate,false);
            Refresh(display,false);Assert.That(icons[0].enabled,Is.True);Assert.That(icons[1].enabled,Is.False);
            typeof(Drive424PairCollisions).GetField("<IsColliding>k__BackingField",Hidden).SetValue(gate,true);
            input.SetPhysicsActive(false);Refresh(display,false);
            Assert.That(icons[0].enabled,Is.True);Assert.That(icons[1].enabled,Is.True);Assert.That(icons[2].enabled,Is.False);
            typeof(Drive424PairInput).GetProperty("PresentationVisible").GetSetMethod(true).Invoke(input,new object[]{false});
            Refresh(display,false);Assert.That(icons.All(icon=>icon.enabled),Is.True);
            input.SetPhysicsActive(true);
            typeof(Drive424PairInput).GetProperty("PresentationVisible").GetSetMethod(true).Invoke(input,new object[]{true});
            Refresh(display,false);Assert.That(icons.All(icon=>!icon.enabled),Is.True);
            var gap=Field<Text[]>(display,"gaps")[slot].rectTransform;
            var name=Field<Text[]>(display,"names")[slot].rectTransform.parent.GetComponent<RectTransform>();
            Assert.That(name.anchoredPosition.x+name.rect.width,Is.LessThanOrEqualTo(icons[0].rectTransform.anchoredPosition.x));
            Assert.That(icons[2].rectTransform.anchoredPosition.x+icons[2].rectTransform.rect.width,Is.LessThanOrEqualTo(gap.anchoredPosition.x));
        } finally {UnityEngine.Object.DestroyImmediate(owner);UnityEngine.Object.DestroyImmediate(remote);}
    }
}
