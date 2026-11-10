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
    static Drive424AppearanceData Data() => new Drive424AppearanceData {
        version = 1, accountUid = "mac-driver", displayName = "424 driver", colourId = "teal"
    };
}
#endif
