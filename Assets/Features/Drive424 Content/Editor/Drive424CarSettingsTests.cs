using System;
using System.IO;
using UnityEditor;
using NUnit.Framework;
using UnityEngine;

namespace Perrinn.Drive424.EditorTools
{
    public class Drive424CarSettingsTests
    {
        const string Valid = "{\"schemaVersion\":1,\"carId\":\"424\",\"settingsVersion\":1,\"reverseGearLimiter\":0.06}";
        [Test] public void CanonicalExportIsDeterministicAndParses()
        {
            var asset = ScriptableObject.CreateInstance<Drive424CarSettings>();
            try {
                string first = JsonUtility.ToJson(asset.Export(), true);
                Assert.That(first, Is.EqualTo(JsonUtility.ToJson(asset.Export(), true)));
                Assert.That(Drive424CarSettingsData.Parse(first).reverseGearLimiter, Is.EqualTo(0.06f));
            } finally { UnityEngine.Object.DestroyImmediate(asset); }
        }
        [Test] public void SchemaCarAndUnexpectedFieldsAreRejected()
        {
            foreach (var value in new[] { Valid.Replace("\"schemaVersion\":1", "\"schemaVersion\":2"), Valid.Replace("\"424\"", "\"other\""), Valid.Replace("}", ",\"extra\":1}"), Valid.Replace("}", ",\"settingsVersion\":2}") })
                Assert.Throws<InvalidOperationException>(() => Drive424CarSettingsData.Parse(value));
        }
        [Test] public void ProofVariantsUseTheCanonicalExporterWithoutChangingTheAuthoringAsset()
        {
            var source = AssetDatabase.LoadAssetAtPath<Drive424CarSettings>(Drive424CarSettingsExporter.AssetPath);
            Assert.That(source, Is.Not.Null);
            string baseline = JsonUtility.ToJson(source.Export(), true) + "\n";
            var variant = UnityEngine.Object.Instantiate(source);
            try {
                variant.settingsVersion = source.settingsVersion + 1;
                variant.reverseGearLimiter = 0.07f;
                string changed = JsonUtility.ToJson(variant.Export(), true) + "\n";
                Assert.That(changed, Is.Not.EqualTo(baseline));
                Assert.That(JsonUtility.ToJson(source.Export(), true) + "\n", Is.EqualTo(baseline));
                string output = Environment.GetEnvironmentVariable("DRIVE424_SETTINGS_PROOF_ROOT");
                if (!string.IsNullOrEmpty(output)) {
                    Directory.CreateDirectory(output);
                    File.WriteAllText(Path.Combine(output, "settings-v1.json"), baseline);
                    File.WriteAllText(Path.Combine(output, "settings-v2.json"), changed);
                }
            } finally { UnityEngine.Object.DestroyImmediate(variant); }
        }
        [TestCase(-0.01f)] [TestCase(1.01f)] [TestCase(float.NaN)] [TestCase(float.PositiveInfinity)]
        public void UnsupportedValuesAreRejected(float value)
        {
            var data = Drive424CarSettingsData.Parse(Valid);
            data.reverseGearLimiter = value;
            Assert.Throws<InvalidOperationException>(() => data.Validate());
        }
    }
}
