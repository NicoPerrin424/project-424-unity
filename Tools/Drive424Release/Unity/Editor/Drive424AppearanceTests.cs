using System;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;

public class Drive424AppearanceTests
{
    [Test]
    public void PaintChangesOnlyTheAuthoredPanelMaterialAndKeepsSharedAssets()
    {
        var car = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var material = new Material(Shader.Find("Standard")) { name = "CAD White" };
        var original = material.color;
        var renderer = car.GetComponent<Renderer>(); renderer.sharedMaterial = material;
        try {
            Assert.That(Drive424CarPaint.Apply(car, "white"), Is.EqualTo(1));
            var properties = new MaterialPropertyBlock(); renderer.GetPropertyBlock(properties, 0); Assert.That(properties.isEmpty, Is.True);
            Assert.That(Drive424CarPaint.Apply(car, "sage"), Is.EqualTo(1));
            renderer.GetPropertyBlock(properties, 0); Assert.That(Vector4.Distance(properties.GetColor("_Color"), new Drive424AppearanceData { colourId = "sage" }.Paint), Is.LessThan(.00001f));
            Assert.That(material.color, Is.EqualTo(original));
            material.name = "CAD Carbon"; Assert.That(Drive424CarPaint.Apply(car, "coral"), Is.EqualTo(0));
            Assert.Throws<InvalidDataException>(() => Drive424CarPaint.Apply(car, "neon"));
        } finally { UnityEngine.Object.DestroyImmediate(car); UnityEngine.Object.DestroyImmediate(material); }
    }

    [Test]
    public void NamesRemainOnTheTwoFrontSidePanelsAndFixedRearBodyworkAsTheCarMoves()
    {
        var car = new GameObject("car");
        try {
            var label = car.AddComponent<Drive424DriverLabel>();
            label.Initialize(car.transform, new Drive424AppearanceData { displayName = "Nico", colourId = "white" });
            var names = label.NameRenderers; Assert.That(names.Length, Is.EqualTo(3));
            foreach (var renderer in names) {
                var text = renderer.GetComponent<TextMesh>();
                Assert.That(text.text, Is.EqualTo("Nico")); Assert.That(text.richText, Is.False);
                Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo("PERRINN/Drive 424/Driver name"));
                var local = renderer.transform.localPosition;
                Assert.That(local.z < -3.7f || Mathf.Abs(local.z + .64f) < .0001f, Is.True);
                if (local.z < -3.7f) { Assert.That(local.x, Is.LessThan(0)); Assert.That(renderer.bounds.size.y, Is.EqualTo(.06f).Within(.001f)); }
                else Assert.That(renderer.bounds.size.y, Is.EqualTo(.11f).Within(.001f));
            }
            var position = names[0].transform.localPosition; var scale = names[0].transform.localScale; var rotation = names[0].transform.localRotation;
            car.transform.SetPositionAndRotation(new Vector3(50, 4, 70), Quaternion.Euler(0, 95, 0));
            Assert.That(names[0].transform.position, Is.EqualTo(car.transform.TransformPoint(position)));
            Assert.That(names[0].transform.localScale, Is.EqualTo(scale)); Assert.That(names[0].transform.localRotation, Is.EqualTo(rotation));
        } finally { UnityEngine.Object.DestroyImmediate(car); }
    }

    [Test]
    public void LongPlainTextNamesFitThePhysicalPanelWidths()
    {
        var car = new GameObject("car");
        try {
            var label = car.AddComponent<Drive424DriverLabel>();
            label.Initialize(car.transform, new Drive424AppearanceData { displayName = "<b>A very long driver name with ordinary text</b>", colourId = "white" });
            foreach (var renderer in label.NameRenderers) {
                Assert.That(renderer.GetComponent<TextMesh>().richText, Is.False);
                float width = renderer.localBounds.size.x * renderer.transform.localScale.x;
                Assert.That(width, Is.LessThanOrEqualTo(renderer.transform.localPosition.z < -3.7f ? .3001f : .6601f));
            }
        } finally { UnityEngine.Object.DestroyImmediate(car); }
    }

    [Test]
    public void SnapshotRequiresTheMatchingAccountAndExactFileHash()
    {
        string path = Path.GetTempFileName();
        try {
            var data = new Drive424AppearanceData { version = 1, accountUid = "driver", displayName = "Nicolas Perrin", colourId = "blue" };
            File.WriteAllText(path, JsonUtility.ToJson(data)); string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
            Assert.That(Drive424AppearanceData.Read(path, hash, "driver").displayName, Is.EqualTo(data.displayName));
            Assert.Throws<InvalidDataException>(() => Drive424AppearanceData.Read(path, hash, "other"));
            Assert.Throws<InvalidDataException>(() => Drive424AppearanceData.Read(path, new string('0', 64), "driver"));
            Assert.That(Drive424AppearanceData.Read(null, null, null), Is.Null);
        } finally { File.Delete(path); }
    }
}
