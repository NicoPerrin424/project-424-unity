using System;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424CarVisibilityTests
{
    sealed class Car : IDisposable
    {
        public readonly GameObject Root;
        public readonly Perrinn424CarController Vehicle;
        public readonly Renderer Mesh;
        public readonly Drive424PairClient Peer;
        public readonly Drive424CloneDetail Detail;
        readonly Material material;
        public Car(string name, Car owner = null, bool bot = false)
        {
            Root = new GameObject(name); Root.SetActive(false);
            var body = Root.AddComponent<Rigidbody>(); body.isKinematic = true; body.useGravity = false;
            Vehicle = Root.AddComponent<Perrinn424CarController>(); Vehicle.enabled = false;
            var hull = Root.AddComponent<BoxCollider>(); hull.size = new Vector3(2, 1, 5); hull.enabled = false;
            var penalty = Root.AddComponent<Perrinn424CollisionPenalty>(); penalty.enabled = false; penalty.bodyCollider = hull;
            var graphic = GameObject.CreatePrimitive(PrimitiveType.Cube); graphic.transform.SetParent(Root.transform, false);
            Mesh = graphic.GetComponent<Renderer>();
            material = new Material(Shader.Find("Standard")); Mesh.sharedMaterial = material;
            Object.DestroyImmediate(graphic.GetComponent<Collider>());
            var audio = Root.AddComponent<AudioSource>(); audio.playOnAwake = false;
            Root.SetActive(true);
            if (owner == null) return;
            Peer = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
            typeof(Drive424PairClient).GetField("<Latest>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(Peer, new Drive424PairProtocol.State { replayBot = bot });
            var input = Root.AddComponent<Drive424PairInput>(); input.enabled = false; input.Owner = owner.Vehicle; input.Client = Peer;
            Detail = new Drive424CloneDetail(Vehicle, input);
            typeof(Drive424CloneDetail).GetField("presentationValid", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Detail, true);
            Detail.SetRendering(true);
        }
        public void Dispose() { Detail?.Dispose(); Peer?.Dispose(); Object.DestroyImmediate(Root); Object.DestroyImmediate(material); }
    }
    [TestCase(false)] [TestCase(true)]
    public void HumanAndBotCarsUseTheSameOverlapRuleAndKeepAudioAndContactState(bool bot)
    {
        using var owner = new Car("Driving car"); using var other = new Car("Other car", owner, bot);
        var visibility = owner.Root.GetComponent<Drive424CarVisibility>();
        other.Root.transform.position = Vector3.right * 2.01f; visibility.Refresh();
        Assert.That(other.Mesh.forceRenderingOff, Is.False);
        other.Root.transform.position = Vector3.right * 1.9f; visibility.Refresh();
        var block = new MaterialPropertyBlock(); other.Mesh.GetPropertyBlock(block, 0);
        Assert.That(block.GetColor("_Color").a, Is.EqualTo(.5f).Within(.0001));
        other.Root.transform.position = Vector3.zero; visibility.Refresh();
        Assert.That(other.Mesh.forceRenderingOff, Is.True); Assert.That(owner.Mesh.forceRenderingOff, Is.False);
        Assert.That(other.Root.GetComponent<AudioSource>().enabled, Is.True);
        Assert.That(other.Root.GetComponent<BoxCollider>().enabled, Is.False);
        other.Root.transform.position = Vector3.right * 3.5f; visibility.Refresh();
        Assert.That(other.Mesh.forceRenderingOff, Is.True);
        AssertAudio(other, 0);
        other.Root.transform.position = Vector3.right * 3.6f; visibility.Refresh();
        other.Mesh.GetPropertyBlock(block, 0);
        Assert.That(block.GetColor("_Color").a, Is.EqualTo(.5f).Within(.0001));
        AssertAudio(other, .5f);
        other.Root.transform.position = Vector3.right * 3.71f; visibility.Refresh();
        Assert.That(other.Mesh.forceRenderingOff, Is.False);
        AssertAudio(other, 1);
    }
    static void AssertAudio(Car car, float gain)
    {
        var filter = car.Root.GetComponent<Drive424CarAudioFilter>(); Assert.That(filter, Is.Not.Null);
        var samples = new[] { 1f, -1f };
        typeof(Drive424CarAudioFilter).GetMethod("OnAudioFilterRead", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(filter, new object[] { samples, 2 });
        Assert.That(samples[0], Is.EqualTo(gain).Within(.0001f));
        Assert.That(samples[1], Is.EqualTo(-gain).Within(.0001f));
    }
    [Test] public void PausedReplayUsesTheViewedCarAndSwitchesTheSolidCarImmediately()
    {
        using var parked = new Car("Parked source");
        using var first = new Car("Recorded human", parked); using var second = new Car("Recorded bot", parked, true);
        parked.Vehicle.paused = true; parked.Root.transform.position = Vector3.right * 100;
        var visibility = parked.Root.GetComponent<Drive424CarVisibility>();
        first.Detail.CameraObserved = true; visibility.Refresh();
        Assert.That(first.Mesh.forceRenderingOff, Is.False); Assert.That(second.Mesh.forceRenderingOff, Is.True);
        float old = Time.timeScale;
        try {
            Time.timeScale = 0;
            Drive424CarVisibility.PrepareView(parked.Root.transform, second.Root.transform);
            Assert.That(second.Mesh.forceRenderingOff, Is.False, "Restore before a camera captures inspection materials");
            first.Detail.CameraObserved = false; second.Detail.CameraObserved = true; visibility.Refresh();
            Assert.That(second.Mesh.forceRenderingOff, Is.False); Assert.That(first.Mesh.forceRenderingOff, Is.True);
            second.Root.transform.position = Vector3.forward * 8; visibility.Refresh();
            Assert.That(first.Mesh.forceRenderingOff, Is.False, "Render-frame changes do not depend on advancing playback time");
        } finally { Time.timeScale = old; }
    }
    [Test] public void ViewingARemoteCarAlsoFadesTheOriginalCarAndSeparatelyParkedSourcesStayHidden()
    {
        using var owner = new Car("Driving car"); using var other = new Car("Viewed remote", owner);
        var visibility = owner.Root.GetComponent<Drive424CarVisibility>();
        Drive424CarVisibility.PrepareView(owner.Root.transform, other.Root.transform); visibility.Refresh();
        Assert.That(owner.Mesh.forceRenderingOff, Is.True); Assert.That(other.Mesh.forceRenderingOff, Is.False);
        using (var hold = new Drive424ReplaySourceHold(owner.Vehicle)) {
            visibility.Refresh(); Assert.That(owner.Mesh.forceRenderingOff, Is.True);
            Drive424CarVisibility.ReleaseView(owner.Root.transform); visibility.Refresh();
            Assert.That(owner.Mesh.forceRenderingOff, Is.True, "Changing replay view cannot reveal the parked source");
        }
        Assert.That(owner.Mesh.forceRenderingOff, Is.False);
    }
    [Test] public void HiddenCarsCannotBeRevealedByFadingAndDisposalRestoresTheDrivingCar()
    {
        using var owner = new Car("Driving car"); using var other = new Car("Other car", owner);
        var visibility = owner.Root.GetComponent<Drive424CarVisibility>();
        int actorsBefore = Object.FindObjectsOfType<Rigidbody>().Length;
        other.Detail.SetRendering(false); visibility.Refresh();
        Assert.That(other.Mesh.forceRenderingOff, Is.True);
        other.Detail.SetRendering(true);
        Drive424CarVisibility.PrepareView(owner.Root.transform, other.Root.transform); visibility.Refresh();
        Assert.That(owner.Mesh.forceRenderingOff, Is.True);
        other.Detail.Dispose(); visibility.Refresh();
        Assert.That(owner.Mesh.forceRenderingOff, Is.False, "Closing replay/leaving restores the original car");
        Assert.That(Object.FindObjectsOfType<Rigidbody>().Length, Is.EqualTo(actorsBefore), "Query hull actors are released with their car");
    }
    [Test] public void SourcePaintChangesBetweenViewVisitsArePreservedByTheNextFade()
    {
        using var owner = new Car("Driving car"); using var other = new Car("Viewed remote", owner);
        var visibility = owner.Root.GetComponent<Drive424CarVisibility>();
        Drive424CarVisibility.PrepareView(owner.Root.transform, other.Root.transform); visibility.Refresh();
        Drive424CarVisibility.ReleaseView(owner.Root.transform); visibility.Refresh();
        var paint = new MaterialPropertyBlock(); var colour = new Color(.2f, .3f, .7f, 1);
        paint.SetColor("_Color", colour); owner.Mesh.SetPropertyBlock(paint, 0);
        Drive424CarVisibility.PrepareView(owner.Root.transform, other.Root.transform); visibility.Refresh();
        Drive424CarVisibility.ReleaseView(owner.Root.transform); visibility.Refresh();
        owner.Mesh.GetPropertyBlock(paint, 0);
        Assert.That(Vector4.Distance(paint.GetColor("_Color"), colour), Is.LessThan(.00001));
    }

}
