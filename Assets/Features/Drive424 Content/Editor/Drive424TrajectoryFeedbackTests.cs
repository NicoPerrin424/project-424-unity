using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424TrajectoryFeedbackTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Set(object target, string name, object value) => target.GetType().GetField(name, Hidden).SetValue(target, value);
    sealed class Rig : IDisposable
    {
        public readonly GameObject Source = GameObject.CreatePrimitive(PrimitiveType.Cube), Physics = new GameObject("Physics origin"), Panel = new GameObject("Panel");
        public readonly RecordedLap Lap = ScriptableObject.CreateInstance<RecordedLap>();
        public readonly Drive424LiveRuntime Runtime;
        public readonly Drive424LiveFeedback Feedback;
        public readonly Drive424PairClient Peer;
        public sealed class Forecast : IDisposable {
            public readonly GameObject Root=new GameObject("Forecast pose fixture");
            public void Dispose()=>Object.DestroyImmediate(Root);
        }
        public readonly Forecast Graphics;
        public readonly Drive424CloneDetail Detail;
        readonly UdpClient socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        public Rig()
        {
            Source.SetActive(false); Panel.SetActive(false);
            Lap.frequency = 1; Lap.lapTime = 4;
            Lap.samples = new List<Sample>();
            for (int i = 0; i < 4; i++) Lap.samples.Add(new Sample { position = new Vector3(0, 2, i * 10), rotation = Quaternion.identity });
            Source.AddComponent<Autopilot>().recordedLap = Lap;
            Runtime = Source.AddComponent<Drive424LiveRuntime>();
            Peer = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
            var state = new Drive424PairProtocol.State { slot = 1, sequence = 1, sentAt = Drive424PairClient.Now, sourceTime = 1, simulationRate = 1,
                timed = true, rotation = Quaternion.identity, position = new Vector3(.2f, 2.03f, 7) };
            typeof(Drive424PairClient).GetMethod("Accept", Hidden).Invoke(Peer, new object[] { state, Drive424PairClient.Now, 0d });
            var connection = (Drive424LiveConnection)FormatterServices.GetUninitializedObject(typeof(Drive424LiveConnection));
            var peers = new Drive424PairClient[Drive424LiveConnection.Capacity]; peers[1] = Peer;
            Set(connection, "peers", peers); Set(connection, "socket", socket); Set(connection, "editorEcho", true);
            Source.transform.position = new Vector3(0, 2, 6); Set(Runtime, "connection", connection);
            var clone = (Drive424PairClone)FormatterServices.GetUninitializedObject(typeof(Drive424PairClone));
            Set(clone, "<Root>k__BackingField", Physics);
            var remotes = (Array)typeof(Drive424LiveRuntime).GetField("remotes", Hidden).GetValue(Runtime);
            var remote = Activator.CreateInstance(remotes.GetType().GetElementType(), true);
            remote.GetType().GetField("Clone").SetValue(remote, clone); remotes.SetValue(remote, 1);
            Detail=(Drive424CloneDetail)FormatterServices.GetUninitializedObject(typeof(Drive424CloneDetail));
            Set(clone,"<Detail>k__BackingField",Detail);
            Set(Detail,"rendering",new Drive424CloneRendering(Physics));
            Set(Detail,"input",Source.AddComponent<Drive424PairInput>());
            Graphics=new Forecast();Graphics.Root.transform.SetPositionAndRotation(state.position,state.rotation);
            Physics.transform.position = new Vector3(-.4f, 2.1f, 4);
            // A centre of mass / mesh offset must never replace the recorded root origin.
            Physics.AddComponent<Rigidbody>().centerOfMass = new Vector3(0, .65f, 1.2f);
            Feedback = Panel.AddComponent<Drive424LiveFeedback>(); Feedback.Session = Runtime; Set(Feedback, "cameraSlot", 1);
        }
        public Drive424TrajectoryHistory.Point Step()
        {
            Set(Detail,"<PredictionValid>k__BackingField",Graphics.Root.activeSelf);
            Set(Detail,"<Prediction>k__BackingField",new Drive424TrackingTarget{position=Graphics.Root.transform.position,rotation=Graphics.Root.transform.rotation});
            typeof(Drive424LiveFeedback).GetMethod("LateUpdate", Hidden).Invoke(Feedback, null);
            return Feedback.TrajectoryHistory.At(Feedback.TrajectoryHistory.Count - 1);
        }
        public void Dispose()
        {
            Set(Runtime, "stopped", true); Set(Runtime, "connection", null);
            Graphics.Dispose();socket.Dispose();
            Object.DestroyImmediate(Panel); Object.DestroyImmediate(Source); Object.DestroyImmediate(Physics); Object.DestroyImmediate(Lap);
        }
    }
    static Texture2D Plot(Drive424TrajectoryGraphs graphs, string axis = "lateral") =>
        (Texture2D)typeof(Drive424TrajectoryGraphs).GetField(axis, Hidden).GetValue(graphs);
    static bool Green(Color32 colour) => colour.g > 240 && colour.b < 200;
    [TestCase("lateral")] [TestCase("vertical")] [TestCase("longitudinal")] [TestCase("pitch")] [TestCase("roll")] [TestCase("yaw")]
    public void ContinuousGraphicsSamplesDrawASolidTraceAtEveryTimeColumn(string axis)
    {
        var history = new Drive424TrajectoryHistory();
        for (int i = 0; i <= 99; i++) history.Add(i * .101, Vector2.zero, Vector2.zero, 0, 0, Vector2.zero, Vector2.zero);
        using var graphs = new Drive424TrajectoryGraphs(); graphs.Paint(history, 10);
        var texture = Plot(graphs, axis); int zero = Mathf.RoundToInt((Drive424TrajectoryGraphs.Height - 1) * .5f);
        for (int x = 1; x < Drive424TrajectoryGraphs.Width - 1; x++) {
            Assert.That(Green(texture.GetPixel(x, zero)), Is.True, "missing valid time column " + x);
            Color32 edge = texture.GetPixel(x, zero - 1);
            Assert.That(edge.b, Is.GreaterThan(240), "Coincident physics must remain visible");
        }
    }
    [Test] public void PlotStillLeavesAnActualMissingSampleGap()
    {
        var history = new Drive424TrajectoryHistory();
        for (int i = 0; i <= 99; i++) history.Add(i * .101, Vector2.zero,
            i == 49 ? new Vector2(float.NaN, float.NaN) : Vector2.zero);
        using var graphs = new Drive424TrajectoryGraphs(); graphs.Paint(history, 10);
        var texture = Plot(graphs); int zero = Mathf.RoundToInt((Drive424TrajectoryGraphs.Height - 1) * .5f);
        Assert.That(Green(texture.GetPixel(164, zero)), Is.False);
        Assert.That(Green(texture.GetPixel(159, zero)), Is.True);
        Assert.That(Green(texture.GetPixel(170, zero)), Is.True);
    }
    [Test] public void RenderedEnvelopeIncludesASpikeThatDisappearedBeforeTheRepaint()
    {
        var history = new Drive424TrajectoryHistory();
        history.Add(0, Vector2.zero, Vector2.zero);
        history.Add(.01, Vector2.zero, new Vector2(.2f, 0));
        history.Add(.02, Vector2.zero, Vector2.zero);
        using var graphs = new Drive424TrajectoryGraphs(); graphs.Paint(history, .02);
        var texture = Plot(graphs); int x = Drive424TrajectoryGraphs.Width - 1;
        Assert.That(Green(texture.GetPixel(x, Drive424TrajectoryGraphs.Height - 1)), Is.True,
            "The full bucket excursion must reach the plotted maximum even though its last value is zero");
    }
    [TestCase("pitch", 3)] [TestCase("roll", 4)] [TestCase("yaw", 5)]
    public void AngularPlotsPreserveSpikesBetweenRepaints(string axis, int index)
    {
        var history = new Drive424TrajectoryHistory();
        var spike = index == 3 ? new Vector3(2, 0, 0) : index == 4 ? new Vector3(0, 2, 0) : new Vector3(0, 0, 2);
        history.Add(0, Vector2.zero, Vector2.zero, 0, 0, Vector2.zero, Vector2.zero);
        history.Add(.01, Vector2.zero, Vector2.zero, 0, 0, Vector2.zero, spike);
        history.Add(.02, Vector2.zero, Vector2.zero, 0, 0, Vector2.zero, Vector2.zero);
        using var graphs = new Drive424TrajectoryGraphs(); graphs.Paint(history, .02);
        Assert.That(Green(Plot(graphs, axis).GetPixel(Drive424TrajectoryGraphs.Width - 1, Drive424TrajectoryGraphs.Height - 1)), Is.True);
    }
    [Test] public void AngularOverlayUsesEachDisplayedRootAndContinuesWhenModelsAreNotRendered()
    {
        using var rig = new Rig();
        rig.Physics.transform.rotation = Quaternion.Euler(-3, 20, -2);
        rig.Graphics.Root.transform.rotation = Quaternion.Euler(4, -40, 5);
        var point = rig.Step();
        Assert.That(point.PhysicsAngles.x, Is.EqualTo(3).Within(.001)); Assert.That(point.PhysicsAngles.y, Is.EqualTo(2).Within(.001));
        Assert.That(point.GraphicsAngles.x, Is.EqualTo(-4).Within(.001)); Assert.That(point.GraphicsAngles.y, Is.EqualTo(-5).Within(.001));
        Assert.That(point.PhysicsAngles.z, Is.EqualTo(20).Within(.001)); Assert.That(point.GraphicsAngles.z, Is.EqualTo(-40).Within(.001));
        rig.Runtime.SetEditorCloneRendering(false); rig.Feedback.TrajectoryHistory.Break(); point = rig.Step();
        Assert.That(point.GraphicsAngles.x, Is.EqualTo(-4).Within(.001));
        rig.Graphics.Root.SetActive(false); rig.Feedback.TrajectoryHistory.Break(); point = rig.Step();
        Assert.That(float.IsNaN(point.GraphicsAngles.x), Is.True); Assert.That(float.IsNaN(point.PhysicsAngles.x), Is.False);
    }
    [Test] public void OverlaySamplesBothActualRootsWithoutCentreOfMassOrMeshOffsets()
    {
        using var rig = new Rig(); var point = rig.Step();
        Assert.That(point.Physics.x, Is.EqualTo(-.4f).Within(.0001)); Assert.That(point.Physics.y, Is.EqualTo(.1f).Within(.0001));
        Assert.That(point.Graphics.x, Is.EqualTo(.2f).Within(.0001)); Assert.That(point.Graphics.y, Is.EqualTo(.03f).Within(.0001));
    }
    [Test] public void LongitudinalComparesBothRootsWithTheOriginalAtTheSameDisplayedTime()
    {
        using var rig = new Rig(); var point = rig.Step();
        Assert.That(point.PhysicsLongitudinal, Is.EqualTo(-2).Within(.0001), "Physics is behind the original at Z=6");
        Assert.That(point.GraphicsLongitudinal, Is.EqualTo(1).Within(.0001), "Graphics is ahead of the original");
        // All three cars can lie on the trajectory while having different longitudinal errors.
        rig.Physics.transform.position = new Vector3(0, 2, 4);
        rig.Graphics.Root.transform.position = new Vector3(0, 2, 7);
        rig.Source.transform.rotation = Quaternion.Euler(0, 180, 0);
        rig.Feedback.TrajectoryHistory.Break(); point = rig.Step();
        Assert.That(point.Physics.x, Is.Zero.Within(.0001)); Assert.That(point.Graphics.x, Is.Zero.Within(.0001));
        Assert.That(point.PhysicsLongitudinal, Is.EqualTo(2).Within(.0001));
        Assert.That(point.GraphicsLongitudinal, Is.EqualTo(-1).Within(.0001));
        rig.Runtime.SetEditorCloneRendering(false);
        rig.Feedback.TrajectoryHistory.Break(); point = rig.Step();
        Assert.That(point.GraphicsLongitudinal, Is.EqualTo(-1).Within(.0001), "Renderer-only hiding must not stop graph sampling");
    }
    [Test] public void MultiplayerMeasuresOnlyLateralAndVerticalAgainstTheRecording()
    {
        using var rig = new Rig();
        Set(rig.Runtime.Connection, "editorEcho", false);
        rig.Source.transform.position=new Vector3(2000,500,2000);
        var point = rig.Step();
        Assert.That(float.IsNaN(point.PhysicsLongitudinal), Is.True);
        Assert.That(float.IsNaN(point.GraphicsLongitudinal), Is.True);
        Assert.That(point.Physics.x,Is.EqualTo(-.4f).Within(.0001));Assert.That(point.Physics.y,Is.EqualTo(.1f).Within(.0001));
        Assert.That(point.Graphics.x,Is.EqualTo(.2f).Within(.0001));Assert.That(point.Graphics.y,Is.EqualTo(.03f).Within(.0001));
        Assert.That(float.IsNaN(point.GraphicsAngles.z), Is.True);
    }
    [Test] public void HiddenGraphicsAndStalePeerProduceGapsRatherThanZeroOrHeldValues()
    {
        using var rig = new Rig(); rig.Step(); rig.Graphics.Root.SetActive(false); rig.Feedback.TrajectoryHistory.Break();
        var point = rig.Step(); Assert.That(float.IsNaN(point.Graphics.x), Is.True); Assert.That(float.IsNaN(point.Physics.x), Is.False);
        Set(rig.Peer, "<ReceivedAt>k__BackingField", Drive424PairClient.Now - 1); rig.Feedback.TrajectoryHistory.Break();
        point = rig.Step(); Assert.That(float.IsNaN(point.Physics.x), Is.True); Assert.That(float.IsNaN(point.Graphics.y), Is.True);
    }
    [TestCase(Drive424CloneDetailLevel.Physics)]
    [TestCase(Drive424CloneDetailLevel.Predicted)]
    public void BriefGraphicsVisibilityGapsDoNotDeselectThePeerOrEraseTheAnalysisWindow(Drive424CloneDetailLevel mode)
    {
        using var rig = new Rig();
        Set(rig.Detail,"<Level>k__BackingField",mode);
        rig.Step(); rig.Feedback.TrajectoryHistory.Break(); rig.Step();
        var first = rig.Feedback.TrajectoryHistory.At(0);
        rig.Graphics.Root.SetActive(false);
        typeof(Drive424LiveFeedback).GetMethod("EnsureCameraSlot", Hidden).Invoke(rig.Feedback, null);
        Assert.That(typeof(Drive424LiveFeedback).GetField("cameraSlot", Hidden).GetValue(rig.Feedback), Is.EqualTo(1));
        rig.Feedback.TrajectoryHistory.Break(); var gap = rig.Step();
        Assert.That(rig.Feedback.TrajectoryHistory.Count, Is.EqualTo(3));
        Assert.That(rig.Feedback.TrajectoryHistory.At(0).Time, Is.EqualTo(first.Time));
        Assert.That(float.IsNaN(gap.Graphics.x), Is.True);
        Assert.That(float.IsNaN(gap.Physics.x), Is.False, "Available physics data must keep being sampled");
        rig.Graphics.Root.SetActive(true); rig.Feedback.TrajectoryHistory.Break(); var recovered = rig.Step();
        Assert.That(rig.Feedback.TrajectoryHistory.Count, Is.EqualTo(4));
        Assert.That(float.IsNaN(recovered.Graphics.x), Is.False);
    }
    [Test] public void MissingSnapshotsAndAWaitingPeerKeepTheSelectedSeatAndExistingHistory()
    {
        using var rig = new Rig(); rig.Step();
        Set(rig.Peer, "<HasSnapshot>k__BackingField", false);
        rig.Graphics.Root.SetActive(false);
        typeof(Drive424LiveFeedback).GetMethod("EnsureCameraSlot", Hidden).Invoke(rig.Feedback, null);
        rig.Feedback.TrajectoryHistory.Break(); var gap = rig.Step();
        Assert.That(typeof(Drive424LiveFeedback).GetField("cameraSlot", Hidden).GetValue(rig.Feedback), Is.EqualTo(1));
        Assert.That(rig.Feedback.TrajectoryHistory.Count, Is.EqualTo(2));
        Assert.That(float.IsNaN(gap.Physics.x), Is.True);
    }
    [Test] public void PeerEpochBreaksTheTraceAndChangingTheLapDoesNotAffectOriginalCarErrors()
    {
        using var rig = new Rig(); rig.Step(); rig.Feedback.TrajectoryHistory.Break(); rig.Step();
        Assert.That(rig.Feedback.TrajectoryHistory.Count, Is.EqualTo(2));
        int segment = rig.Feedback.TrajectoryHistory.At(1).Segment;
        Set(rig.Peer, "<ReferenceEpoch>k__BackingField", 2u); var resumed = rig.Step();
        Assert.That(rig.Feedback.TrajectoryHistory.Count, Is.EqualTo(3));
        Assert.That(resumed.Segment, Is.Not.EqualTo(segment));
        rig.Source.GetComponent<Autopilot>().recordedLap = null;
        rig.Feedback.TrajectoryHistory.Break();
        var point = rig.Step(); Assert.That(rig.Feedback.TrajectoryHistory.Count, Is.EqualTo(4)); Assert.That(float.IsNaN(point.Physics.x), Is.False);
    }    [Test] public void EveryAxisUsesTheOriginalEvenAwayFromTheLapAndWithNoRecording()
    {
        using var rig=new Rig();
        rig.Source.GetComponent<Autopilot>().recordedLap=null;
        rig.Source.transform.SetPositionAndRotation(new Vector3(1000,40,-3000),Quaternion.Euler(-12,75,8));
        var source=rig.Source.transform;
        rig.Physics.transform.SetPositionAndRotation(source.position,source.rotation);
        rig.Graphics.Root.transform.SetPositionAndRotation(source.position,source.rotation);
        var zero=rig.Step();
        Assert.That(zero.Physics.magnitude+zero.Graphics.magnitude,Is.LessThan(.0001));
        Assert.That(zero.PhysicsAngles.magnitude+zero.GraphicsAngles.magnitude,Is.LessThan(.001));
        Assert.That(Mathf.Abs(zero.PhysicsLongitudinal)+Mathf.Abs(zero.GraphicsLongitudinal),Is.LessThan(.0001));
        rig.Physics.transform.position=source.TransformPoint(new Vector3(2,3,-4));
        rig.Graphics.Root.transform.position=source.TransformPoint(new Vector3(-1,-2,5));
        rig.Physics.transform.rotation=source.rotation*Quaternion.Euler(-2,4,-3);
        rig.Graphics.Root.transform.rotation=source.rotation*Quaternion.Euler(5,-6,7);
        rig.Feedback.TrajectoryHistory.Break();var point=rig.Step();
        Assert.That(point.Physics.x,Is.EqualTo(2).Within(.001));Assert.That(point.Physics.y,Is.EqualTo(3).Within(.001));
        Assert.That(point.PhysicsLongitudinal,Is.EqualTo(-4).Within(.001));
        Assert.That(point.Graphics.x,Is.EqualTo(-1).Within(.001));Assert.That(point.Graphics.y,Is.EqualTo(-2).Within(.001));
        Assert.That(point.GraphicsLongitudinal,Is.EqualTo(5).Within(.001));
        Assert.That(point.PhysicsAngles.x,Is.EqualTo(2).Within(.001));Assert.That(point.PhysicsAngles.y,Is.EqualTo(3).Within(.001));Assert.That(point.PhysicsAngles.z,Is.EqualTo(4).Within(.001));
        Assert.That(point.GraphicsAngles.x,Is.EqualTo(-5).Within(.001));Assert.That(point.GraphicsAngles.y,Is.EqualTo(-7).Within(.001));Assert.That(point.GraphicsAngles.z,Is.EqualTo(-6).Within(.001));
    }
    [Test] public void MultiplayerPaintsOnlyItsTwoTrajectoryPlots()
    {
        var history=new Drive424TrajectoryHistory();history.Add(0,Vector2.zero,Vector2.zero);
        using var graphs=new Drive424TrajectoryGraphs();graphs.Paint(history,0,false);
        Assert.That(Plot(graphs,"lateral"),Is.Not.Null);Assert.That(Plot(graphs,"vertical"),Is.Not.Null);
        foreach(string axis in new[]{"longitudinal","pitch","roll","yaw"})Assert.That(Plot(graphs,axis),Is.Null);
    }

}
