using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Perrinn424.EditorTools
{
    // The original OBJ bytes live in ordinary Git as gzip files outside Assets.
    // Restore their importer metadata too: Unity can remove orphaned .meta files
    // during the first import of a fresh checkout, before editor scripts compile.
    [InitializeOnLoad]
    public static class LeMansGeometry
    {
        public const string ArchiveDirectory = "Tools/LeMansGeometry";

        [Serializable]
        public class Manifest
        {
            public GeometryFile[] files;
        }

        [Serializable]
        public class GeometryFile
        {
            public string path;
            public string archive;
            public long size;
            public string sha256;
            public string metadata;
        }

        static LeMansGeometry()
        {
            EditorApplication.delayCall += RestoreOnLoad;
        }

        private static void RestoreOnLoad()
        {
            try
            {
                string root = ProjectRoot();
                string fingerprint = Fingerprint(root);
                string stamp = Path.Combine(root, "Library/LeMansGeometry/verified.txt");
                if (fingerprint.Length > 0 && File.Exists(stamp) && File.ReadAllText(stamp) == fingerprint) return;
                Restore();
            }
            catch (Exception exception)
            {
                Debug.LogError("[LeMansGeometry] " + exception.Message);
            }
        }

        // Also usable in CI with -executeMethod, before building the project.
        [MenuItem("PERRINN 424/Circuits/Le Mans/Restore and verify geometry", priority = 102)]
        public static void Restore()
        {
            string root = ProjectRoot();
            int restored = RestoreProject(root);
            if (restored > 0)
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Debug.Log("[LeMansGeometry] Restored " + restored + " geometry/metadata files from Git archives.");
            }
            string stamp = Path.Combine(root, "Library/LeMansGeometry/verified.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(stamp));
            File.WriteAllText(stamp, Fingerprint(root));
        }

        public static int RestoreProject(string projectRoot)
        {
            string directory = Path.Combine(projectRoot, ArchiveDirectory);
            string manifestPath = Path.Combine(directory, "manifest.json");
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(manifestPath));
            if (manifest == null || manifest.files == null || manifest.files.Length == 0)
                throw new InvalidDataException("Le Mans geometry manifest is empty: " + manifestPath);

            int restored = 0;
            foreach (var entry in manifest.files)
            {
                ValidateEntry(entry);
                string destination = Path.Combine(projectRoot, entry.path);
                bool exists = File.Exists(destination);
                if (exists && !Matches(destination, entry))
                    throw new InvalidDataException("Local geometry differs from the committed archive: " + entry.path +
                        ". Back up your edits, then repack with Tools/LeMansGeometry/pack.py, or remove the local OBJ " +
                        "and use Perrinn 424 > Le Mans > Restore and Verify Geometry. The local file was preserved.");

                if (!exists)
                {
                    string temporaryDirectory = Path.Combine(projectRoot, "Library/LeMansGeometry");
                    Directory.CreateDirectory(temporaryDirectory);
                    string temporary = Path.Combine(temporaryDirectory, Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        try
                        {
                            using (var input = File.OpenRead(Path.Combine(directory, entry.archive)))
                            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
                            using (var output = File.Create(temporary))
                                gzip.CopyTo(output);
                        }
                        catch (IOException exception)
                        {
                            throw new InvalidDataException("Could not restore " + entry.archive + ": " + exception.Message, exception);
                        }

                        if (!Matches(temporary, entry))
                            throw new InvalidDataException("Le Mans archive failed its size/SHA-256 check: " + entry.archive);

                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        // Write the original GUID and model settings before importing the restored OBJ.
                        File.WriteAllText(destination + ".meta", entry.metadata, new UTF8Encoding(false));
                        File.Move(temporary, destination);
                        restored++;
                    }
                    finally
                    {
                        if (File.Exists(temporary)) File.Delete(temporary);
                    }
                }
                else if (!File.Exists(destination + ".meta") ||
                         ReadGuid(File.ReadAllText(destination + ".meta")) != ReadGuid(entry.metadata))
                {
                    File.WriteAllText(destination + ".meta", entry.metadata, new UTF8Encoding(false));
                    restored++;
                }
            }
            return restored;
        }

        private static bool Matches(string path, GeometryFile entry)
        {
            if (new FileInfo(path).Length != entry.size) return false;
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() == entry.sha256;
        }

        private static string ProjectRoot()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        }

        // Hash full geometry on first restore, explicit verification, or changes.
        // Ordinary domain reloads only inspect the manifest and file timestamps.
        private static string Fingerprint(string root)
        {
            string text = File.ReadAllText(Path.Combine(root, ArchiveDirectory, "manifest.json"));
            var manifest = JsonUtility.FromJson<Manifest>(text);
            if (manifest == null || manifest.files == null || manifest.files.Length == 0) return "";
            var fingerprint = new StringBuilder(text);
            foreach (var entry in manifest.files)
            {
                ValidateEntry(entry);
                var model = new FileInfo(Path.Combine(root, entry.path));
                var metadata = new FileInfo(model.FullName + ".meta");
                if (!model.Exists || !metadata.Exists) return "";
                fingerprint.Append('|').Append(model.Length).Append(':').Append(model.LastWriteTimeUtc.Ticks)
                    .Append(':').Append(metadata.Length).Append(':').Append(metadata.LastWriteTimeUtc.Ticks);
            }
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(fingerprint.ToString())));
        }

        private static void ValidateEntry(GeometryFile entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.path) ||
                !entry.path.StartsWith("Assets/Locations/Le Mans/", StringComparison.Ordinal) ||
                !entry.path.EndsWith(".obj", StringComparison.Ordinal) ||
                entry.path.Contains("..") || entry.path.Contains("\\") ||
                string.IsNullOrEmpty(entry.archive) || Path.GetFileName(entry.archive) != entry.archive ||
                entry.archive.Contains("\\") || entry.size <= 0 ||
                string.IsNullOrEmpty(entry.sha256) || entry.sha256.Length != 64 ||
                ReadGuid(entry.metadata).Length != 32)
                throw new InvalidDataException("Invalid Le Mans geometry manifest entry.");
        }

        private static string ReadGuid(string metadata)
        {
            if (metadata == null) return "";
            using (var reader = new StringReader(metadata))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    if (line.StartsWith("guid: ", StringComparison.Ordinal)) return line.Substring(6).Trim();
            }
            return "";
        }
    }
}
