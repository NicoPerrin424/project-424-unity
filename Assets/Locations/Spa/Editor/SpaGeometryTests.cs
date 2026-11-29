using System;
using System.IO;
using NUnit.Framework;
using Perrinn424.EditorTools;
using UnityEngine;

public sealed class SpaGeometryTests
{
    [Test] public void ArchivesRestoreExactModelsAndRejectLocalEditsAndUnsafePaths()
    {
        string root = Path.Combine(Path.GetTempPath(), "spa-geometry-" + Guid.NewGuid().ToString("N"));
        string source = Path.GetFullPath(SpaGeometry.ArchiveDirectory);
        string destination = Path.Combine(root, SpaGeometry.ArchiveDirectory);
        Directory.CreateDirectory(destination);
        try {
            string text = File.ReadAllText(Path.Combine(source, "manifest.json"));
            var manifest = JsonUtility.FromJson<SpaGeometry.Manifest>(text);
            File.WriteAllText(Path.Combine(destination, "manifest.json"), text);
            foreach (var file in manifest.files) foreach (string archive in file.archives)
                File.Copy(Path.Combine(source, archive), Path.Combine(destination, archive));
            Assert.That(SpaGeometry.RestoreProject(root), Is.EqualTo(2));
            Assert.That(SpaGeometry.RestoreProject(root), Is.Zero, "Restoration must be idempotent.");
            foreach (var entry in manifest.files) {
                string path = Path.Combine(root, entry.path);
                Assert.That(new FileInfo(path).Length, Is.EqualTo(entry.size));
                Assert.That(File.ReadAllText(path + ".meta"), Is.EqualTo(entry.metadata));
            }
            string graphics = Path.Combine(root, manifest.files[0].path);
            byte changed;
            using (var stream = new FileStream(graphics, FileMode.Open, FileAccess.ReadWrite)) {
                int original = stream.ReadByte(); changed = (byte)(original ^ 1); stream.Position = 0; stream.WriteByte(changed);
            }
            Assert.Throws<InvalidDataException>(() => SpaGeometry.RestoreProject(root));
            using (var stream = File.OpenRead(graphics)) Assert.That(stream.ReadByte(), Is.EqualTo(changed), "Locally edited source must be preserved.");
            manifest.files[0].path = "../outside.fbx";
            File.WriteAllText(Path.Combine(destination, "manifest.json"), JsonUtility.ToJson(manifest));
            Assert.Throws<InvalidDataException>(() => SpaGeometry.RestoreProject(root));
        } finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
