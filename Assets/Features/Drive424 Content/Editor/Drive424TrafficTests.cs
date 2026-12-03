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
    [Test] public void RacePresentationUpdatesOnlyItsOwnMiniDashAndClearsOnCancellationOrSessionExit() {
        var owner = new GameObject("Race dash owner"); owner.SetActive(false);
        var other = new GameObject("Other car dash"); other.SetActive(false);
        try {
            Perrinn424.DashboardDisplay Dash(GameObject car) {
                var child = new GameObject("Mini dash"); child.transform.SetParent(car.transform);
                var dash = child.AddComponent<Perrinn424.DashboardDisplay>();
                dash.raceLights = Enumerable.Range(0, 5).Select(i => {
                    var lamp = new GameObject("Light " + i, typeof(RectTransform), typeof(Image));
                    lamp.transform.SetParent(child.transform); return lamp.GetComponent<Image>();
                }).ToArray();
                var message = new GameObject("Race message", typeof(RectTransform), typeof(Text));
                message.transform.SetParent(child.transform); dash.raceMessage = message.GetComponent<Text>();
                dash.ShowRaceLights(0, false); return dash;
            }
            var ownDash = Dash(owner); var otherDash = Dash(other);
            var display = owner.AddComponent<Drive424TrafficDisplay>(); display.Initialize(owner.transform);
            var hudLights = Field<Image[]>(display, "raceLights");
            display.ShowRace("Grid in 6 s", 0, false);
            Assert.That(ownDash.raceMessage.enabled, Is.False);
            display.ShowRace("Lights in 20 s", 0, false, null, true);
            Assert.That(ownDash.raceMessage.enabled, Is.True);
            Assert.That(ownDash.raceMessage.text, Is.EqualTo("Lights in 20 s"));
            Assert.That(otherDash.raceMessage.enabled, Is.False);
            Assert.That(ownDash.raceLights.All(light => light.enabled && light.color == (Color)new Color32(52, 69, 82, 255)), Is.True);
            Assert.That(otherDash.raceLights.All(light => !light.enabled), Is.True);
            for (int reds = 1; reds <= 5; reds++) {
                display.ShowRace("Start", reds, false);
                Assert.That(ownDash.raceLights.All(light => light.enabled), Is.True);
                for (int i = 0; i < 5; i++)
                    Assert.That(ownDash.raceLights[i].color.r > ownDash.raceLights[i].color.g, Is.EqualTo(i < reds));
                Assert.That(hudLights.Count(light => light.color.r > light.color.g), Is.EqualTo(reds));
                Assert.That(otherDash.raceLights.All(light => !light.enabled), Is.True);
            }
            display.ShowRace("Go", 0, true);
            Assert.That(ownDash.raceLights.All(light => light.enabled && light.color.g > light.color.r), Is.True);
            display.EndSession(true);
            Assert.That(ownDash.raceMessage.enabled, Is.False);
            Assert.That(ownDash.raceLights.All(light => !light.enabled), Is.True);
            display.ShowRace("Start", 5, false);
            display.ShowRace("Start cancelled", 0, false);
            Assert.That(ownDash.raceMessage.enabled, Is.True);
            Assert.That(ownDash.raceLights.All(light => !light.enabled), Is.True);
            display.ShowRace("Go", 0, true);
            typeof(Drive424TrafficDisplay).GetMethod("OnDisable", Hidden).Invoke(display, null);
            Assert.That(ownDash.raceMessage.enabled, Is.False);
            Assert.That(ownDash.raceLights.All(light => !light.enabled), Is.True);
            display.ShowRace(null, 0, false, null, true);
            Assert.That(ownDash.raceLights.All(light => !light.enabled), Is.True, "Clearing the race must also clear unlit lamps.");
        } finally {UnityEngine.Object.DestroyImmediate(owner);UnityEngine.Object.DestroyImmediate(other);}
    }
    [Test] public void DisabledDisplayIsNotDuplicatedByPersistentHudDiscovery() {
        var owner=new GameObject("Singleton traffic owner");owner.SetActive(false);
        try {
            var display=Drive424TrafficDisplay.Ensure(owner.transform);display.enabled=false;
            Assert.That(Drive424TrafficDisplay.Ensure(owner.transform),Is.SameAs(display));
            Assert.That(owner.GetComponents<Drive424TrafficDisplay>().Length,Is.EqualTo(1));
        } finally {UnityEngine.Object.DestroyImmediate(owner);}
    }
    [Test] public void SignsAndFinishLineWrappingDescribeNearbyTraffic() {
        Assert.That(Drive424TrafficTrace.Gap(20, 21, 100), Is.EqualTo(-1));
        Assert.That(Drive424TrafficTrace.Gap(20, 18, 100), Is.EqualTo(2));
        Assert.That(Drive424TrafficTrace.Gap(99, 1, 100), Is.EqualTo(-2));
        Assert.That(Drive424TrafficTrace.Gap(1, 99, 100), Is.EqualTo(2));
        Assert.That(Drive424TrafficTrace.FormatGap(-.01f), Is.EqualTo("0.0 s"));
        Assert.That(Drive424TrafficTrace.FormatGap(-1), Is.EqualTo("−1.0 s"));
        Assert.That(Drive424TrafficTrace.FormatGap(2), Is.EqualTo("+2.0 s"));
    }
    [TestCase(-1f)] [TestCase(1f)]
    public void AllFourOpponentsRemainListedWhenEveryoneIsOnTheSameSide(float direction) {
        var selection = new Drive424TrafficSelection();
        foreach(float gap in new[]{1f,2,3,4})selection.Consider(new Drive424TrafficEntry{Id=gap.ToString(),Gap=gap*direction});
        selection.Complete();
        Assert.That(selection.Rows.Count(row=>row.HasValue),Is.EqualTo(4));
        Assert.That(selection.Rows.Where(row=>row.HasValue).Select(row=>row.Value.Id).Distinct().Count(),Is.EqualTo(4));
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
    [Test] public void UnknownGapsKeepEveryDriverAndRecoverMeasuredOrder() {
        var selection=new Drive424TrafficSelection();
        selection.Consider(new Drive424TrafficEntry{Id="ahead",Gap=-2});
        selection.Consider(new Drive424TrafficEntry{Id="behind",Gap=3});selection.Complete();
        selection.Clear();
        selection.Consider(new Drive424TrafficEntry{Id="behind",Gap=float.NaN});
        selection.Consider(new Drive424TrafficEntry{Id="ahead",Gap=float.NaN});selection.Complete();
        Assert.That(selection.Rows.Take(2).Select(row=>row.Value.Id),Is.EqualTo(new[]{"ahead","behind"}));
        selection.Clear();
        selection.Consider(new Drive424TrafficEntry{Id="ahead",Gap=4});
        selection.Consider(new Drive424TrafficEntry{Id="behind",Gap=-1});selection.Complete();
        Assert.That(selection.Rows.Take(2).Select(row=>row.Value.Id),Is.EqualTo(new[]{"behind","ahead"}));
        selection.Clear();selection.Complete();Assert.That(selection.Rows,Is.All.Null);
    }
    [Test] public void UnknownNewDriversRemainAlongsideMeasuredCars() {
        var selection=new Drive424TrafficSelection();
        selection.Consider(new Drive424TrafficEntry{Id="unknown",Gap=float.NaN});
        selection.Consider(new Drive424TrafficEntry{Id="ahead",Gap=-2});
        selection.Consider(new Drive424TrafficEntry{Id="behind",Gap=3});selection.Complete();
        Assert.That(selection.Rows.Count(row=>row.HasValue),Is.EqualTo(3));
        Assert.That(selection.Rows[0].Value.Id,Is.EqualTo("ahead"));
        Assert.That(selection.Rows[1].Value.Id,Is.EqualTo("behind"));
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
            Assert.That(trace.TryTime(new Vector3(10, 0, -24.9f), out float time), Is.True);
            Assert.That(time, Is.EqualTo(10).Within(.001));
            Assert.That(trace.TryTime(new Vector3(10, 0, -25.1f), out _), Is.False);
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
            Assert.That(new Drive424TrafficTrace(lap).TryTime(new Vector3(-.1f, 0, 0), out _), Is.True);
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
            string GapFor(string id) => gaps[Array.IndexOf(Field<string[]>(display,"rowIds"),id)].text;
            var panel = Field<RectTransform>(display, "panel");
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(2));
            Assert.That(GapFor("ahead"), Is.EqualTo("−5.0 s"));
            foreach(string countdown in new[]{"Next race in 4 min","Grid in 60 s","Start in 5 s","Go"}) {
                display.ShowRace(countdown,3,false);Refresh(display,true);
                Assert.That(rows.Count(row=>row.activeSelf),Is.EqualTo(2),"Countdown must preserve the driver list");
                Assert.That(GapFor("ahead"),Is.EqualTo("−5.0 s"));
                var raceRect=Field<GameObject>(display,"racePanel").GetComponent<RectTransform>();
                Assert.That(raceRect.anchoredPosition.y-raceRect.rect.height,Is.GreaterThanOrEqualTo(rows[0].GetComponent<RectTransform>().anchoredPosition.y));
            }
            display.ShowRace(null,0,false);Refresh(display,true);
            ahead.transform.position = new Vector3(1000, 0, 0);
            Refresh(display, true);
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(2));
            Assert.That(GapFor("ahead"), Is.EqualTo("—"));
            owner.transform.position = new Vector3(1000, 0, 1000);
            Refresh(display, true);
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(2));
            Assert.That(GapFor("behind"), Is.EqualTo("—"));
            owner.transform.position = new Vector3(5, 0, 0);
            ahead.transform.position = new Vector3(10, 0, 0);
            Refresh(display, true);
            fresh = false; Refresh(display, false);
            Assert.That(panel.gameObject.activeSelf, Is.True);
            Assert.That(rows[0].activeSelf, Is.True);
            Assert.That(GapFor("ahead"), Is.EqualTo("…"));
            Assert.That(display.GetComponentsInChildren<Text>(true).Any(text=>text.text=="Waiting for updates"),Is.False);
            fresh = true; Refresh(display, false);
            Assert.That(GapFor("ahead"), Is.EqualTo("—"), "An old numeric gap must not reappear before projection refresh.");
            Refresh(display, true);
            Assert.That(GapFor("ahead"), Is.EqualTo("−5.0 s"));
            Time.timeScale = 0; Refresh(display, false);
            Assert.That(panel.gameObject.activeSelf, Is.True, "The session indicator remains visible while paused.");
            Time.timeScale = 1; Refresh(display, false);
            Assert.That(panel.gameObject.activeSelf, Is.True);
            display.Remove("ahead"); Refresh(display, false);
            Assert.That(rows.Count(row => row.activeSelf), Is.EqualTo(1));
            display.Remove("behind"); Refresh(display, false);
            Assert.That(panel.gameObject.activeSelf, Is.True, "An empty traffic list retains the session indicator.");
        } finally {
            Time.timeScale = oldScale;
            var canvas = Field<Canvas>(display, "canvas");
            if (canvas) UnityEngine.Object.DestroyImmediate(canvas.gameObject);
            UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(ahead);
            UnityEngine.Object.DestroyImmediate(behind); UnityEngine.Object.DestroyImmediate(lap);
        }
    }
    [Test] public void PeerPresenceSurvivesMissingAndRecreatedCloneWithoutGrantingPhysicsFreshness() {
        var owner=new GameObject("Peer row owner");owner.SetActive(false);
        var graphic=new GameObject("Disposable clone");
        var display=owner.AddComponent<Drive424TrafficDisplay>();
        using var peer=(Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient),true);
        try {
            display.Initialize(owner.transform);
            typeof(Drive424PairClient).GetField("<HasSnapshot>k__BackingField",Hidden).SetValue(peer,true);
            typeof(Drive424PairClient).GetField("<ReceivedAt>k__BackingField",Hidden).SetValue(peer,Drive424PairClient.Now-.3);
            display.RegisterPeer("peer",peer,new Drive424TrafficDriver{displayName="Present without graphics"});
            Refresh(display,true);
            var rows=Field<GameObject[]>(display,"rows");
            Assert.That(rows.Count(row=>row.activeSelf),Is.EqualTo(1));
            display.BindClone("peer",graphic.transform);display.BindClone("peer",null);
            Refresh(display,true);Assert.That(rows.Count(row=>row.activeSelf),Is.EqualTo(1));
            int slot=Array.FindIndex(rows,row=>row.activeSelf);
            Assert.That(Field<Drive424TrafficStatusIcon[][]>(display,"indicators")[slot].All(icon=>!icon.enabled),Is.True,
                "Missing clones cannot advertise available capabilities");
            Assert.That(peer.HasFreshSnapshot,Is.False);
            Assert.That(display.TryGetGap("peer",Drive424PairClient.Now,out _),Is.False);
            typeof(Drive424PairClient).GetField("<HasSnapshot>k__BackingField",Hidden).SetValue(peer,false);
            Refresh(display,true);Assert.That(rows.Count(row=>row.activeSelf),Is.Zero);
        } finally {UnityEngine.Object.DestroyImmediate(owner);UnityEngine.Object.DestroyImmediate(graphic);}
    }
    [TestCase(false)] [TestCase(true)]
    public void OwnPositionSeparatesAllMeasuredOpponentsAndUnplacedRowsWithoutHeadings(bool vr)
    {
        var owner=new GameObject("Grouped traffic owner");owner.SetActive(false);
        var mount=new GameObject("HUD mount",typeof(RectTransform));
        var display=owner.AddComponent<Drive424TrafficDisplay>();var lap=SquareLap();
        var peers=new GameObject[9];var fresh=Enumerable.Repeat(true,9).ToArray();
        try {
            owner.AddComponent<Autopilot>().recordedLap=lap;owner.transform.position=new Vector3(10,0,0);
            display.Initialize(owner.transform,"Nico");
            if(vr)typeof(Drive424TrafficDisplay).GetMethod("SetVrPresentation",Hidden).Invoke(display,new object[]{mount.transform,null});
            else typeof(Drive424TrafficDisplay).GetMethod("SetDesktopPresentation",Hidden).Invoke(display,new object[]{mount.transform});
            for(int i=0;i<9;i++) {
                int slot=i;peers[i]=new GameObject("Opponent "+i);peers[i].transform.position=new Vector3(i<4 ? 12+i*.5f : 2+(i-4)*.5f,0,0);
                display.Register("peer-"+i,peers[i].transform,new Drive424TrafficDriver{displayName="Opponent "+i},()=>fresh[slot]);
            }
            GameObject Row(int i)=>Field<GameObject[]>(display,"rows")[Array.IndexOf(Field<string[]>(display,"rowIds"),"peer-"+i)];
            float Top(GameObject go)=>-go.GetComponent<RectTransform>().anchoredPosition.y;
            float Bottom(GameObject go)=>Top(go)+go.GetComponent<RectTransform>().rect.height;
            var marker=Field<GameObject>(display,"ownPosition");
            Assert.That(Field<Text>(display,"ownPositionText").text,Is.EqualTo("Nico · You"));
            Refresh(display,true);
            Assert.That(Bottom(Row(1)),Is.LessThan(Top(marker)));
            Assert.That(Bottom(marker),Is.LessThan(Top(Row(4))));
            Assert.That(Field<GameObject[]>(display,"rows").Count(row=>row.activeSelf),Is.EqualTo(9));
            display.ShowRace("Start in 5 s",3,false);Refresh(display,true);
            Assert.That(Bottom(Row(8)),Is.LessThanOrEqualTo((int)typeof(Drive424TrafficDisplay).GetField("PanelHeight",BindingFlags.Static|BindingFlags.NonPublic).GetRawConstantValue()));
            // Freshness changes must immediately remove the row's ahead/behind claim.
            fresh[0]=false;Refresh(display,false);
            Assert.That(Field<int[]>(display,"rowSides")[Array.IndexOf(Field<string[]>(display,"rowIds"),"peer-0")],Is.Zero);
            Assert.That(Top(Row(0)),Is.GreaterThan(Bottom(Row(8))));
            Assert.That(Field<GameObject>(display,"unknownDivider").activeSelf,Is.True);
            Assert.That(Bottom(Row(0)),Is.LessThanOrEqualTo((int)typeof(Drive424TrafficDisplay).GetField("PanelHeight",BindingFlags.Static|BindingFlags.NonPublic).GetRawConstantValue()));
            fresh[0]=true;
            // Every opponent can be ahead or behind; the marker follows the actual partition.
            for(int i=0;i<9;i++)peers[i].transform.position=new Vector3(12+i*.5f,0,0);
            Refresh(display,true);Assert.That(Enumerable.Range(0,9).All(i=>Bottom(Row(i))<Top(marker)),Is.True);
            for(int i=0;i<9;i++)peers[i].transform.position=new Vector3(2+i*.5f,0,0);
            Refresh(display,true);Assert.That(Enumerable.Range(0,9).All(i=>Top(Row(i))>Bottom(marker)),Is.True);
            for(int i=0;i<9;i++)peers[i].transform.position=new Vector3(1000,0,0);
            Refresh(display,true);Assert.That(marker.activeSelf,Is.False);
            Assert.That(Field<GameObject[]>(display,"rows").Count(row=>row.activeSelf),Is.EqualTo(9));
            Assert.That(mount.GetComponentsInChildren<Text>(true).Any(text=>new[]{"Relative times","Waiting for updates","Gap unavailable"}.Contains(text.text)),Is.False);
        } finally {
            var panel=Field<RectTransform>(display,"panel");if(panel)UnityEngine.Object.DestroyImmediate(panel.gameObject);
            var canvas=Field<Canvas>(display,"canvas");if(canvas)UnityEngine.Object.DestroyImmediate(canvas.gameObject);
            UnityEngine.Object.DestroyImmediate(owner);UnityEngine.Object.DestroyImmediate(mount);
            foreach(var peer in peers)if(peer)UnityEngine.Object.DestroyImmediate(peer);
            UnityEngine.Object.DestroyImmediate(lap);
        }
    }
    [TestCase(null)] [TestCase("A very long driver name that cannot fit on a single line")]
    public void OwnPositionHasReadableFallbackAndBoundedName(string name)
    {
        var owner=new GameObject("Own name owner");owner.SetActive(false);var display=owner.AddComponent<Drive424TrafficDisplay>();
        try {
            display.Initialize(owner.transform,name);var text=Field<Text>(display,"ownPositionText");
            if(name==null)Assert.That(text.text,Is.EqualTo("You"));
            else Assert.That(text.text,Does.EndWith("… · You"));
            Assert.That(text.preferredWidth,Is.LessThanOrEqualTo(text.rectTransform.rect.width));
        } finally {UnityEngine.Object.DestroyImmediate(owner);}
    }
    [TestCase(false)] [TestCase(true)]
    public void SessionStateRemainsOneLineWithoutPeersAndDoesNotMoveTraffic(bool vr) {
        var owner=new GameObject("Session indicator owner");owner.SetActive(false);
        var mount=new GameObject("Session HUD mount",typeof(RectTransform));
        var remote=new GameObject("Session opponent");
        var display=owner.AddComponent<Drive424TrafficDisplay>();
        try {
            display.Initialize(owner.transform);
            if(vr)typeof(Drive424TrafficDisplay).GetMethod("SetVrPresentation",Hidden).Invoke(display,new object[]{mount.transform,null});
            else typeof(Drive424TrafficDisplay).GetMethod("SetDesktopPresentation",Hidden).Invoke(display,new object[]{mount.transform});
            Refresh(display,true);
            var label=Field<Text>(display,"sessionLabel");
            Assert.That(label.text,Is.EqualTo("Driving solo"));
            var position=label.rectTransform.anchoredPosition;
            foreach(var phase in new[]{"joining","active","reconnecting","active","disconnected"}) {
                display.ShowSession(phase);Refresh(display,true);
                Assert.That(Field<RectTransform>(display,"panel").gameObject.activeSelf,Is.True);
                Assert.That(Field<GameObject[]>(display,"rows").Any(row=>row.activeSelf),Is.False);
                Assert.That(label.text,Is.EqualTo(phase=="active"?"Session connected":phase=="joining"?"Joining session…":phase=="reconnecting"?"Reconnecting…":"Session disconnected"));
                Assert.That(label.preferredWidth,Is.LessThanOrEqualTo(label.rectTransform.rect.width));
                Assert.That(label.preferredHeight,Is.LessThanOrEqualTo(label.rectTransform.rect.height));
                Assert.That(label.rectTransform.anchoredPosition,Is.EqualTo(position));
            }
            display.ShowSession("active");
            display.Register("peer",remote.transform,new Drive424TrafficDriver{displayName="Other driver"},()=>true);
            display.ShowRace("Start in 5 s",3,false);Refresh(display,true);
            var race=Field<GameObject>(display,"racePanel").GetComponent<RectTransform>();
            Assert.That(-label.rectTransform.anchoredPosition.y+label.rectTransform.rect.height,Is.LessThan(-race.anchoredPosition.y));
            var row=Field<GameObject[]>(display,"rows").Single(item=>item.activeSelf).GetComponent<RectTransform>();
            var rowPosition=row.anchoredPosition;
            display.ShowSession("reconnecting");Refresh(display,false);
            Assert.That(label.text,Is.EqualTo("Reconnecting…"));
            Assert.That(Field<Text[]>(display,"gaps").First(text=>text.transform.parent.gameObject.activeSelf).text,Is.EqualTo("…"));
            Assert.That(row.anchoredPosition,Is.EqualTo(rowPosition));
            display.EndSession(false);display.Remove("peer");Refresh(display,true);
            Assert.That(label.text,Is.EqualTo("Session disconnected"));
            Assert.That(Field<RectTransform>(display,"panel").gameObject.activeSelf,Is.True);
        } finally {
            var panel=Field<RectTransform>(display,"panel");if(panel)UnityEngine.Object.DestroyImmediate(panel.gameObject);
            UnityEngine.Object.DestroyImmediate(owner);UnityEngine.Object.DestroyImmediate(remote);UnityEngine.Object.DestroyImmediate(mount);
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
    [Test] public void AvailabilityIconsShowEnabledCapabilitiesWithoutCoveringNamesOrGap()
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
            Assert.That(icons.All(icon=>icon.enabled),Is.True,"All indicators show when all capabilities are available");
            typeof(Drive424PairCollisions).GetField("<IsColliding>k__BackingField",Hidden).SetValue(gate,false);
            Refresh(display,false);Assert.That(icons[0].enabled,Is.False);Assert.That(icons[1].enabled,Is.True);
            typeof(Drive424PairCollisions).GetField("<IsColliding>k__BackingField",Hidden).SetValue(gate,true);
            input.SetPhysicsActive(false);Refresh(display,false);
            Assert.That(icons[0].enabled,Is.False);Assert.That(icons[1].enabled,Is.False);Assert.That(icons[2].enabled,Is.True);
            typeof(Drive424PairInput).GetProperty("PresentationVisible").GetSetMethod(true).Invoke(input,new object[]{false});
            Refresh(display,false);Assert.That(icons.All(icon=>!icon.enabled),Is.True);
            input.SetPhysicsActive(true);
            typeof(Drive424PairInput).GetProperty("PresentationVisible").GetSetMethod(true).Invoke(input,new object[]{true});
            Refresh(display,false);Assert.That(icons.All(icon=>icon.enabled),Is.True);
            var gap=Field<Text[]>(display,"gaps")[slot].rectTransform;
            var name=Field<Text[]>(display,"names")[slot].rectTransform.parent.GetComponent<RectTransform>();
            Assert.That(name.anchoredPosition.x+name.rect.width,Is.LessThanOrEqualTo(icons[2].rectTransform.anchoredPosition.x));
            Assert.That(icons[2].rectTransform.anchoredPosition.x,Is.LessThan(icons[1].rectTransform.anchoredPosition.x));
            Assert.That(icons[1].rectTransform.anchoredPosition.x,Is.LessThan(icons[0].rectTransform.anchoredPosition.x));
            Assert.That(icons[0].rectTransform.anchoredPosition.x+icons[0].rectTransform.rect.width,Is.LessThanOrEqualTo(gap.anchoredPosition.x));
        } finally {UnityEngine.Object.DestroyImmediate(owner);UnityEngine.Object.DestroyImmediate(remote);}
    }
}
