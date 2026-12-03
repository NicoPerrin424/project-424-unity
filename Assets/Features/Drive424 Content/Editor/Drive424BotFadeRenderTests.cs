using System;
using System.IO;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public sealed class Drive424BotFadeRenderTests
{
    [Test] public void AuthoredCarFadesIncludingGlassBrandingAndWheelsAndDisappearsCompletely()
    {
        var staging = new GameObject("Inactive source"); staging.SetActive(false);
        var world = new GameObject("Bot fade render proof");
        var textures = new System.Collections.Generic.List<Texture2D>();
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            Assert.That(prefab, Is.Not.Null);
            var source = Object.Instantiate(prefab, staging.transform);
            var owner = Graphics(source, world.transform, "Your car");
            var bot = Graphics(source, world.transform, "Bot");
            Drive424CarPaint.Apply(bot, "coral");
            bot.AddComponent<Drive424DriverLabel>().Initialize(bot.transform,
                new Drive424AppearanceData { displayName = "Bot", colourId = "coral" });
            foreach (var child in bot.GetComponentsInChildren<Transform>()) child.gameObject.layer = 31;
            float low = 0, high = 5;
            // A fixed sixteen-step search positions the real authored convex hulls at half fade.
            for (int step = 0; step < 16; step++) {
                float middle = (low + high) / 2; bot.transform.position = Vector3.right * middle;
                using var probe = new Drive424CarOverlap(owner.GetComponentInChildren<Collider>(), bot.GetComponentInChildren<Collider>());
                if (probe.Opacity < .5f) low = middle; else high = middle;
            }
            var shallowOverlap = Vector3.right * ((low + high) / 2);
            foreach (var renderer in bot.GetComponentsInChildren<Renderer>())
                foreach (var material in renderer.sharedMaterials)
                    Assert.That(material.shader.name.StartsWith("Standard") || material.HasProperty("_Opacity"), Is.True,
                        renderer.name + ": unsupported fading surface " + material.shader.name);
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane); ground.transform.SetParent(world.transform);
            ground.layer = 31; ground.transform.position = new Vector3(0, -.05f, 0);
            var lightObject = new GameObject("Preview daylight"); lightObject.transform.SetParent(world.transform);
            var light = lightObject.AddComponent<Light>(); light.type = LightType.Directional;
            light.intensity = 1.3f; light.cullingMask = 1 << 31; light.transform.rotation = Quaternion.Euler(45, -30, 0);
            var cameraObject = new GameObject("Preview camera"); cameraObject.transform.SetParent(world.transform);
            var camera = cameraObject.AddComponent<Camera>(); camera.enabled = false;
            camera.cullingMask = 1 << 31; camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.14f, .17f, .2f); camera.fieldOfView = 42;
            camera.transform.position = new Vector3(9, 4, 9);
            camera.transform.LookAt(new Vector3(1, .5f, -1.5f));
            using var rendering = new Drive424CloneRendering(bot);
            foreach (var portrait in new[] { false, true }) {
                using var overlap = new Drive424CarOverlap(owner.GetComponentInChildren<Collider>(), bot.GetComponentInChildren<Collider>());
                int width = portrait ? 390 : 1280, height = portrait ? 844 : 720;
                string format = portrait ? "portrait" : "desktop";
                camera.fieldOfView = portrait ? 65 : 42;
                bot.transform.position = Vector3.right * 2.01f;
                Assert.That(overlap.Opacity, Is.EqualTo(1), "Close following/alongside traffic stays solid");
                rendering.SetOpacity(1); var closeBefore = Capture(camera, width, height); textures.Add(closeBefore);
                rendering.SetOpacity(overlap.Opacity); var closeAfter = Capture(camera, width, height); textures.Add(closeAfter);
                Assert.That(Difference(closeBefore, closeAfter), Is.LessThan(.0001));
                Save(closeBefore, format + "-close-before.png"); Save(closeAfter, format + "-close-after.png");
                bot.transform.position = shallowOverlap;
                rendering.SetOpacity(1); var before = Capture(camera, width, height); textures.Add(before);
                Assert.That(overlap.Opacity, Is.EqualTo(.5f).Within(.002f));
                rendering.SetOpacity(overlap.Opacity); var after = Capture(camera, width, height); textures.Add(after);
                Assert.That(Difference(before, after), Is.GreaterThan(.0001), "A fractional fade must change actual pixels");
                Save(before, format + "-before.png"); Save(after, format + "-after-half.png");
                bot.transform.position = new Vector3(.3f, 0, .3f);
                rendering.SetOpacity(1); var overlapBefore = Capture(camera, width, height); textures.Add(overlapBefore);
                Assert.That(overlap.Opacity, Is.Zero);
                rendering.SetOpacity(overlap.Opacity); var overlapAfter = Capture(camera, width, height); textures.Add(overlapAfter);
                Save(overlapBefore, format + "-overlap-before.png"); Save(overlapAfter, format + "-overlap-after.png");
                bot.SetActive(false); var absent = Capture(camera, width, height); textures.Add(absent);
                Assert.That(Difference(overlapAfter, absent), Is.LessThan(.00001), "A fully faded bot leaves no visual output");
                bot.SetActive(true);
                foreach (float gap in new[] { 1.3f, 1.5f, 1.6f, 1.8f }) {
                    bot.transform.position = shallowOverlap + Vector3.right * (.1f + gap);
                    float opacity = overlap.Opacity;
                    bool baseline = Environment.GetEnvironmentVariable("DRIVE424_CLEARANCE_PHASE") == "before";
                    Assert.That(opacity, Is.EqualTo(baseline ? 1 : Mathf.SmoothStep(0, 1, (gap - 1.5f) / .2f)).Within(.01f),
                        "Authored convex body clearance=" + gap);
                    rendering.SetOpacity(opacity);
                    var clear = Capture(camera, width, height); textures.Add(clear);
                    Save(clear, format + "-clearance-" + gap.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + ".png");
                }
            }
            foreach (var renderer in bot.GetComponentsInChildren<Renderer>())
                foreach (var material in renderer.sharedMaterials)
                    Assert.That(ShaderUtil.ShaderHasError(material.shader), Is.False, material.shader.name);
        } finally {
            foreach (var texture in textures) Object.DestroyImmediate(texture);
            Object.DestroyImmediate(world); Object.DestroyImmediate(staging);
        }
    }
    static GameObject Graphics(GameObject source, Transform parent, string name)
    {
        var root = new GameObject(name); root.transform.SetParent(parent);
        foreach (var filter in source.GetComponentsInChildren<MeshFilter>(true)) {
            var original = filter.GetComponent<MeshRenderer>();
            if (!filter.sharedMesh || !original || !original.enabled) continue;
            string path = AnimationUtility.CalculateTransformPath(filter.transform, source.transform);
            if (path.Contains("LOD1") || path.Contains("LOD2") || path.Contains("LOD3")
                || path.Contains("HUD") || path.Contains("Dashboard") || path.Contains("Cameras")) continue;
            var go = new GameObject(filter.name); go.layer = 31; go.transform.SetParent(root.transform);
            go.transform.localPosition = source.transform.InverseTransformPoint(filter.transform.position);
            go.transform.localRotation = Quaternion.Inverse(source.transform.rotation) * filter.transform.rotation;
            go.transform.localScale = filter.transform.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterials = original.sharedMaterials;
            renderer.shadowCastingMode = original.shadowCastingMode;
        }
        var body = source.GetComponentInChildren<Perrinn424CollisionPenalty>(true).bodyCollider as MeshCollider;
        Assert.That(body, Is.Not.Null); Assert.That(body.convex, Is.True);
        var hullObject = new GameObject("Authored body collider"); hullObject.transform.SetParent(root.transform);
        hullObject.transform.localPosition = source.transform.InverseTransformPoint(body.transform.position);
        hullObject.transform.localRotation = Quaternion.Inverse(source.transform.rotation) * body.transform.rotation;
        hullObject.transform.localScale = body.transform.lossyScale;
        var hull = hullObject.AddComponent<MeshCollider>(); hull.sharedMesh = body.sharedMesh; hull.convex = true; hull.enabled = false;
        return root;
    }
    static Texture2D Capture(Camera camera, int width, int height)
    {
        var target = new RenderTexture(width, height, 24);
        var previous = RenderTexture.active;
        try {
            camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0); texture.Apply(); return texture;
        } finally { camera.targetTexture = null; RenderTexture.active = previous; Object.DestroyImmediate(target); }
    }
    static double Difference(Texture2D a, Texture2D b)
    {
        var first = a.GetPixels32(); var second = b.GetPixels32(); double total = 0;
        for (int i = 0; i < first.Length; i++) total += Math.Abs(first[i].r - second[i].r)
            + Math.Abs(first[i].g - second[i].g) + Math.Abs(first[i].b - second[i].b);
        return total / (first.Length * 765d);
    }
    static void Save(Texture2D texture, string name)
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_BOT_FADE_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output); File.WriteAllBytes(Path.Combine(output, name), texture.EncodeToPNG());
    }
}
