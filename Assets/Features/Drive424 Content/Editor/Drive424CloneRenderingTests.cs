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

    [Test] public void OverlapOpacityPreservesPaintAudioAndVisibilityAndReusesTemporaryMaterials()
    {
        var root = new GameObject("Fading bot");
        var material = new Material(Shader.Find("Standard"));
        try {
            var renderer = root.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            var paint = new MaterialPropertyBlock(); paint.SetColor("_Color", new Color(.1f, .3f, .6f, .8f));
            paint.SetFloat("_Glossiness", .45f); renderer.SetPropertyBlock(paint, 0);
            var audio = root.AddComponent<AudioSource>();
            var projector = root.AddComponent<Projector>();
            using var rendering = new Drive424CloneRendering(root);
            rendering.SetOpacity(.5f);
            var faded = renderer.sharedMaterial;
            Assert.That(faded, Is.Not.SameAs(material));
            Assert.That(faded.GetFloat("_ZWrite"), Is.Zero);
            Assert.That(material.GetFloat("_Mode"), Is.Zero, "Never alter the shared asset");
            var actual = new MaterialPropertyBlock(); renderer.GetPropertyBlock(actual, 0);
            Assert.That(actual.GetColor("_Color").r, Is.EqualTo(.1f).Within(.00001f));
            Assert.That(actual.GetColor("_Color").g, Is.EqualTo(.3f).Within(.00001f));
            Assert.That(actual.GetColor("_Color").b, Is.EqualTo(.6f).Within(.00001f));
            Assert.That(actual.GetColor("_Color").a, Is.EqualTo(.4f).Within(.00001f));
            Assert.That(actual.GetFloat("_Glossiness"), Is.EqualTo(.45f));
            Assert.That(renderer.forceRenderingOff, Is.False);
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
            Assert.That(projector.enabled, Is.False);
            rendering.SetOpacity(0);
            Assert.That(renderer.forceRenderingOff, Is.True);
            Assert.That(audio.enabled, Is.True, "Fading must not mute the car");
            rendering.SetEnabled(false); rendering.SetOpacity(1);
            Assert.That(renderer.forceRenderingOff, Is.True, "Overlap fading must not reveal an LOD-hidden car");
            Assert.That(renderer.sharedMaterial, Is.SameAs(material));
            rendering.SetEnabled(true);
            renderer.GetPropertyBlock(actual, 0);
            Assert.That(actual.GetColor("_Color").a, Is.EqualTo(.8f).Within(.00001f));
            Assert.That(projector.enabled, Is.True);
            for (int pass = 0; pass < 3; pass++) {
                rendering.SetOpacity(.3f); Assert.That(renderer.sharedMaterial, Is.SameAs(faded));
                rendering.SetOpacity(1);
            }
            rendering.Dispose();
            Assert.That(faded == null, Is.True, "Disposal releases owned material copies");
        } finally { Object.DestroyImmediate(root); Object.DestroyImmediate(material); }
    }

    [TestCase("PERRINN/CAD Race Glass")]
    [TestCase("PERRINN/CAD Wheel Metal")]
    [TestCase("PERRINN/CAD Branding")]
    [TestCase("PERRINN/Drive 424/Driver name")]
    public void CustomCarSurfacesFadeAndReturnToTheirOriginalMaterials(string shaderName)
    {
        var root = new GameObject("Custom surface");
        var shader = Shader.Find(shaderName); Assert.That(shader, Is.Not.Null);
        var original = new Material(shader);
        try {
            var renderer = root.AddComponent<MeshRenderer>(); renderer.sharedMaterial = original;
            using var rendering = new Drive424CloneRendering(root);
            rendering.SetOpacity(.25f);
            Assert.That(renderer.sharedMaterial.GetFloat("_Opacity"), Is.EqualTo(.25f));
            Assert.That(original.GetFloat("_Opacity"), Is.EqualTo(1));
            if (shaderName == "PERRINN/Drive 424/Driver name") {
                original.mainTexture = Texture2D.whiteTexture;
                rendering.SetOpacity(.25f);
                Assert.That(renderer.sharedMaterial.mainTexture, Is.SameAs(Texture2D.whiteTexture),
                    "A font atlas rebuild must remain visible even when opacity is unchanged");
            }
            rendering.SetOpacity(0); Assert.That(renderer.forceRenderingOff, Is.True);
            rendering.SetOpacity(1); Assert.That(renderer.sharedMaterial, Is.SameAs(original));
        } finally { Object.DestroyImmediate(root); Object.DestroyImmediate(original); }
    }

}
