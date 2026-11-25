#if UNITY_EDITOR
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;
using Perrinn.Drive424.Editor;

public sealed class Drive424EditorPairAppearanceTests
{
    [Test] public void PairedIdentityReplacesPlaceholderAndRestoresPaintOnDisconnect()
    {
        var car = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var paint = new Material(Shader.Find("Standard")) { name = "CAD White" };
        var renderer = car.GetComponent<Renderer>(); renderer.sharedMaterial = paint;
        try {
            var original = new MaterialPropertyBlock(); original.SetColor("_Color", Color.red); renderer.SetPropertyBlock(original, 0);
            var placeholder = car.AddComponent<Drive424DriverLabel>(); placeholder.hideFlags = HideFlags.DontSaveInEditor;
            placeholder.Initialize(car.transform, new Drive424AppearanceData { displayName = "Nico", colourId = "white" });
            using (var appearance = new Drive424EditorPairAppearance(car, Data(), "mac-driver")) {
                Assert.That(placeholder == null, Is.True);
                var labels = car.GetComponents<Drive424DriverLabel>(); Assert.That(labels.Length, Is.EqualTo(1));
                Assert.That(labels[0].NameRenderers.Length, Is.EqualTo(3));
                foreach (var label in labels[0].NameRenderers) Assert.That(label.GetComponent<TextMesh>().text, Is.EqualTo("424 driver"));
                var current = new MaterialPropertyBlock(); renderer.GetPropertyBlock(current, 0);
                Assert.That(Vector4.Distance(current.GetColor("_Color"), Data().Paint), Is.LessThan(.00001f));
                Assert.That(paint.color, Is.EqualTo(Color.white));
            }
            var restored = new MaterialPropertyBlock(); renderer.GetPropertyBlock(restored, 0);
            Assert.That(restored.GetColor("_Color"), Is.EqualTo(Color.red));
            Assert.That(car.GetComponent<Drive424DriverLabel>(), Is.Null);
            using (var reconnect = new Drive424EditorPairAppearance(car, Data(), "mac-driver")) { }
        } finally { UnityEngine.Object.DestroyImmediate(car); UnityEngine.Object.DestroyImmediate(paint); }
    }
    [Test] public void MissingMismatchedAndMalformedIdentityNeverChangesTheCar()
    {
        var car = new GameObject("Editor identity validation");
        try {
            Assert.Throws<InvalidDataException>(() => new Drive424EditorPairAppearance(car, null, "mac-driver"));
            foreach (var change in new Action<Drive424AppearanceData>[] {
                d => d.accountUid = "windows-driver", d => d.version = 2, d => d.colourId = "unknown",
                d => d.displayName = "", d => d.displayName = "invalid\nname", d => d.displayName = new string('x', 101)
            }) {
                var data = Data(); change(data);
                Assert.Throws<InvalidDataException>(() => new Drive424EditorPairAppearance(car, data, "mac-driver"));
                Assert.That(car.GetComponent<Drive424DriverLabel>(), Is.Null);
            }
        } finally { UnityEngine.Object.DestroyImmediate(car); }
    }
    [TestCase("graphite")]
    [TestCase("midnight-blue")]
    [TestCase("racing-green")]
    [TestCase("deep-teal")]
    [TestCase("burnt-copper")]
    [TestCase("petrol-blue")]
    public void DarkPaintUpdatesSideNamesAndIndependentBrandingAndRestoresOnDisconnect(string colour)
    {
        var car = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var other = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var paint = new Material(Shader.Find("Standard")) { name = "CAD White" };
        var ink = new Material(Resources.Load<Shader>("424Branding/Branding"));
        car.GetComponent<Renderer>().sharedMaterials = new[] { paint, ink };
        other.GetComponent<Renderer>().sharedMaterials = new[] { paint, ink };
        try {
            var data = Data(); data.colourId = colour;
            Assert.That(data.DarkPaint, Is.True);
            using (var appearance = new Drive424EditorPairAppearance(car, data, "mac-driver")) {
                var block = new MaterialPropertyBlock();
                car.GetComponent<Renderer>().GetPropertyBlock(block, 1);
                Assert.That(block.GetColor("_InkColor"), Is.EqualTo(Color.white));
                other.GetComponent<Renderer>().GetPropertyBlock(block, 1);
                Assert.That(block.isEmpty, Is.True, "Shared artwork does not share driver ink overrides");
                foreach (var name in car.GetComponentsInChildren<TextMesh>()) Assert.That(name.color, Is.EqualTo(Color.white));
                Drive424CarPaint.Apply(car, "gold");
                foreach (var name in car.GetComponentsInChildren<TextMesh>())
                    Assert.That(name.color, Is.EqualTo(name.name == "Rear left" ? Color.white : Color.black));
                car.GetComponent<Renderer>().GetPropertyBlock(block, 1);
                Assert.That(block.GetColor("_InkColor"), Is.EqualTo(Color.black));
                Assert.That(ink.GetColor("_InkColor"), Is.EqualTo(Color.black));
            }
            var restored = new MaterialPropertyBlock(); car.GetComponent<Renderer>().GetPropertyBlock(restored, 1);
            Assert.That(restored.isEmpty, Is.True);
        } finally {
            UnityEngine.Object.DestroyImmediate(car); UnityEngine.Object.DestroyImmediate(other);
            UnityEngine.Object.DestroyImmediate(paint); UnityEngine.Object.DestroyImmediate(ink);
        }
    }
    [TestCase("graphite")]
    [TestCase("burnt-copper")]
    [TestCase("petrol-blue")]
    public void HatchFinishLeavesBodyReflectionsUnchangedAndRestoresLightPaint(string colour)
    {
        var car=GameObject.CreatePrimitive(PrimitiveType.Cube);
        var paint=new Material(Shader.Find("Standard")) {name="CAD White"};
        paint.SetFloat("_Glossiness",.75f);
        car.GetComponent<Renderer>().sharedMaterial=paint;
        var hatch=GameObject.CreatePrimitive(PrimitiveType.Cube);hatch.name="Roof Hatch White LOD0";
        hatch.transform.SetParent(car.transform,false);hatch.GetComponent<Renderer>().sharedMaterial=paint;
        var bodyProperties=new MaterialPropertyBlock();bodyProperties.SetFloat("_Glossiness",.71f);
        car.GetComponent<Renderer>().SetPropertyBlock(bodyProperties,0);
        try {
            Drive424CarPaint.Apply(car,colour);
            var current=new MaterialPropertyBlock();car.GetComponent<Renderer>().GetPropertyBlock(current,0);
            Assert.That(current.GetFloat("_Glossiness"),Is.EqualTo(.71f),"Main body reflection override is preserved");
            hatch.GetComponent<Renderer>().GetPropertyBlock(current,0);
            Assert.That(current.GetFloat("_Glossiness"),Is.EqualTo(.45f));
            Assert.That(paint.GetFloat("_Glossiness"),Is.EqualTo(.75f),"Shared paint material is unchanged");
            foreach(var light in new[]{"gold","white"}) {
                Drive424CarPaint.Apply(car,colour);Drive424CarPaint.Apply(car,light);
                hatch.GetComponent<Renderer>().GetPropertyBlock(current,0);
                Assert.That(current.GetFloat("_Glossiness"),Is.EqualTo(.75f));
                car.GetComponent<Renderer>().GetPropertyBlock(current,0);
                Assert.That(current.GetFloat("_Glossiness"),Is.EqualTo(.71f));
            }
            hatch.name="Roof Hatch White LOD1";Drive424CarPaint.Apply(car,colour);
            hatch.GetComponent<Renderer>().GetPropertyBlock(current,0);
            Assert.That(current.GetFloat("_Glossiness"),Is.EqualTo(.45f),"Both hatch detail levels match");
        } finally {UnityEngine.Object.DestroyImmediate(car);UnityEngine.Object.DestroyImmediate(paint);}
    }
    static Drive424AppearanceData Data() => new Drive424AppearanceData {
        version = 1, accountUid = "mac-driver", displayName = "424 driver", colourId = "teal"
    };
}
#endif
