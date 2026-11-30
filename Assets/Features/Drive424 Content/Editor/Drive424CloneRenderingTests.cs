using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
public sealed class Drive424CloneRenderingTests
{
    [TestCase(ShadowCastingMode.Off)] [TestCase(ShadowCastingMode.On)]
    [TestCase(ShadowCastingMode.TwoSided)] [TestCase(ShadowCastingMode.ShadowsOnly)]
    public void HidingStopsShadowsAndRestoresTheOriginalRendererState(ShadowCastingMode mode)
    {
        var root=new GameObject("Rendering root");root.SetActive(false);
        var child=GameObject.CreatePrimitive(PrimitiveType.Cube);child.transform.SetParent(root.transform);
        try {
            var renderer=child.GetComponent<Renderer>();renderer.shadowCastingMode=mode;renderer.enabled=false;
            var cache=new Drive424CloneRendering(root);cache.SetEnabled(false);cache.SetEnabled(false);
            Assert.That(renderer.forceRenderingOff,Is.True);Assert.That(renderer.shadowCastingMode,Is.EqualTo(ShadowCastingMode.Off));
            Assert.That(renderer.enabled,Is.False,"Keep authored/animated visibility independent of render suppression");
            cache.SetEnabled(true);cache.SetEnabled(true);
            Assert.That(renderer.forceRenderingOff,Is.False);Assert.That(renderer.shadowCastingMode,Is.EqualTo(mode));
            Assert.That(renderer.enabled,Is.False);
        } finally{Object.DestroyImmediate(root);}
    }    [Test] public void HiddenCarDisablesItsIndependentShadowProjectorAndRestoresOnlyOriginallyEnabledOnes()
    {
        var root=new GameObject("Projected shadow fixture");
        try {
            var active=root.AddComponent<Projector>();
            var child=new GameObject("Disabled optional projector");child.transform.SetParent(root.transform);
            var inactive=child.AddComponent<Projector>();inactive.enabled=false;
            var rendering=new Drive424CloneRendering(root);rendering.SetEnabled(false);
            Assert.That(active.enabled||inactive.enabled,Is.False);
            rendering.SetEnabled(true);Assert.That(active.enabled,Is.True);Assert.That(inactive.enabled,Is.False);
        } finally{Object.DestroyImmediate(root);}
    }

    [Test] public void HiddenAnimatedLampsCannotRenderOrIlluminateAndKeepTheirLatestEnabledState()
    {
        var root=new GameObject("Animated lamp fixture");
        try {
            var mesh=root.AddComponent<MeshRenderer>();
            var light=root.AddComponent<Light>();light.cullingMask=1<<7;light.enabled=false;
            var rendering=new Drive424CloneRendering(root);
            rendering.SetEnabled(false);
            // Lamp controllers may update enabled after replay/LOD suppression.
            mesh.enabled=true;light.enabled=true;
            Assert.That(mesh.forceRenderingOff,Is.True);
            Assert.That(mesh.shadowCastingMode,Is.EqualTo(ShadowCastingMode.Off));
            Assert.That(light.cullingMask,Is.Zero,"A hidden car must illuminate no layers even when a lamp controller enables its light");
            rendering.SetEnabled(true);
            Assert.That(light.cullingMask,Is.EqualTo(1<<7));Assert.That(light.enabled,Is.True);
            light.enabled=false;
            rendering.SetEnabled(false);rendering.SetEnabled(true);
            Assert.That(light.enabled,Is.False,"Visibility must not override lamp animation");
        } finally {Object.DestroyImmediate(root);}
    }

    [Test] public void ReplayHoldSuppressesTheWholeSourceAndRestoresItsAuthoredStateAcrossVisits()
    {
        var root=new GameObject("Inactive parked source");root.SetActive(false);
        try {
            root.AddComponent<Rigidbody>();
            var source=root.AddComponent<Perrinn424CarController>();
            var mesh=root.AddComponent<MeshRenderer>();mesh.shadowCastingMode=ShadowCastingMode.TwoSided;
            var projector=root.AddComponent<Projector>();
            var light=root.AddComponent<Light>();light.cullingMask=1<<6;
            for(int visit=0;visit<2;visit++) {
                using(var hold=new Drive424ReplaySourceHold(source)) {
                    Assert.That(source.paused,Is.True);
                    mesh.enabled=true; // Reproduce the rear-light controller's next Update.
                    Assert.That(mesh.forceRenderingOff,Is.True,"Renderer.enabled alone does not hold animated lamps hidden");
                    Assert.That(mesh.shadowCastingMode,Is.EqualTo(ShadowCastingMode.Off));
                    Assert.That(projector.enabled,Is.False,"The parked source must not leave its blob shadow behind");
                    Assert.That(light.cullingMask,Is.Zero);
                }
                Assert.That(source.paused,Is.False);
                Assert.That(mesh.forceRenderingOff,Is.False);Assert.That(mesh.enabled,Is.True);
                Assert.That(mesh.shadowCastingMode,Is.EqualTo(ShadowCastingMode.TwoSided));
                Assert.That(projector.enabled,Is.True);Assert.That(light.cullingMask,Is.EqualTo(1<<6));
            }
        } finally {Object.DestroyImmediate(root);}
    }

}
