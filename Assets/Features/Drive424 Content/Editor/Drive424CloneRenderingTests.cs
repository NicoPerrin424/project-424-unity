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

}
