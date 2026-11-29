using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Perrinn424.EditorTools
{
    [InitializeOnLoad]
    public static class SpaGeometry
    {
        public const string ArchiveDirectory = "Tools/SpaGeometry";
        [Serializable] public class Manifest { public GeometryFile[] files; }
        [Serializable] public class GeometryFile { public string path, sha256, metadata; public string[] archives; public long size; }
        static SpaGeometry() { EditorApplication.delayCall += RestoreOnLoad; }

        static void RestoreOnLoad()
        {
            try {
                string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string stamp = Path.Combine(root, "Library/SpaGeometry/verified.txt");
                string current = Fingerprint(root);
                if (current.Length > 0 && File.Exists(stamp) && File.ReadAllText(stamp) == current) return;
                Restore();
            } catch (Exception exception) { Debug.LogError("[SpaGeometry] " + exception.Message); }
        }

        [MenuItem("PERRINN 424/Circuits/Spa/Restore and verify geometry")]
        public static void Restore()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            int restored = RestoreProject(root);
            if (restored > 0) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            string stamp = Path.Combine(root, "Library/SpaGeometry/verified.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(stamp));
            File.WriteAllText(stamp, Fingerprint(root));
            Debug.Log("[SpaGeometry] Verified source geometry; restored " + restored + " files.");
        }

        public static int RestoreProject(string root)
        {
            var manifest = ReadManifest(root);
            int restored = 0;
            foreach (var entry in manifest.files)
            {
                string destination = Path.Combine(root, entry.path);
                if (File.Exists(destination) && !Matches(destination, entry))
                    throw new InvalidDataException("Local Spa geometry differs from its archive. The file was preserved: " + entry.path);
                if (!File.Exists(destination))
                {
                    string temporary = Path.Combine(root, "Library/SpaGeometry/" + Guid.NewGuid().ToString("N") + ".tmp");
                    Directory.CreateDirectory(Path.GetDirectoryName(temporary));
                    try {
                        long written = 0;
                        using (var output = File.Create(temporary))
                            foreach (string archive in entry.archives)
                                using (var input = File.OpenRead(Path.Combine(root, ArchiveDirectory, archive)))
                                using (var gzip = new GZipStream(input, CompressionMode.Decompress)) {
                                    var buffer = new byte[65536]; int count;
                                    while ((count = gzip.Read(buffer, 0, buffer.Length)) > 0) {
                                        written += count;
                                        if (written > entry.size) throw new InvalidDataException("Spa archive exceeded its declared size.");
                                        output.Write(buffer, 0, count);
                                    }
                                }
                        if (!Matches(temporary, entry)) throw new InvalidDataException("Spa archive size/SHA-256 mismatch: " + entry.path);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        File.WriteAllText(destination + ".meta", entry.metadata, new UTF8Encoding(false));
                        File.Move(temporary, destination); restored++;
                    } finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                else if (!File.Exists(destination + ".meta") || GuidOf(File.ReadAllText(destination + ".meta")) != GuidOf(entry.metadata)) {
                    File.WriteAllText(destination + ".meta", entry.metadata, new UTF8Encoding(false)); restored++;
                }
            }
            return restored;
        }

        static Manifest ReadManifest(string root)
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Path.Combine(root, ArchiveDirectory, "manifest.json")));
            if (manifest?.files == null || manifest.files.Length != 2 || manifest.files.Select(f => f.path).Distinct().Count() != 2)
                throw new InvalidDataException("Invalid Spa geometry manifest.");
            foreach (var file in manifest.files)
                if ((file.path != "Assets/Locations/Spa/Geometry/Spa_Graphics.fbx" && file.path != "Assets/Locations/Spa/Geometry/Spa_Physics.fbx") ||
                    file.size <= 0 || file.size > 1024L * 1024 * 1024 || !Regex.IsMatch(file.sha256 ?? "", "^[a-f0-9]{64}$") ||
                    !Regex.IsMatch(GuidOf(file.metadata), "^[a-f0-9]{32}$") || file.archives == null || file.archives.Length < 1 || file.archives.Length > 16 ||
                    file.archives.Distinct().Count() != file.archives.Length || file.archives.Any(a => !Regex.IsMatch(a ?? "", "^Spa_(Graphics|Physics)\\.fbx\\.part[0-9]{2}\\.gz$")))
                    throw new InvalidDataException("Invalid Spa geometry manifest entry.");
            return manifest;
        }
        static string GuidOf(string metadata) => Regex.Match(metadata ?? "", "(?m)^guid: ([a-f0-9]{32})\\r?$").Groups[1].Value;
        static bool Matches(string path, GeometryFile file)
        {
            if (new FileInfo(path).Length != file.size) return false;
            using (var stream = File.OpenRead(path)) using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() == file.sha256;
        }
        static string Fingerprint(string root)
        {
            var manifest = ReadManifest(root);
            var text = new StringBuilder(File.ReadAllText(Path.Combine(root, ArchiveDirectory, "manifest.json")));
            foreach (var entry in manifest.files)
                foreach (var path in new[] { entry.path, entry.path + ".meta" }) {
                    var file = new FileInfo(Path.Combine(root, path)); if (!file.Exists) return "";
                    text.Append('|').Append(file.Length).Append(':').Append(file.LastWriteTimeUtc.Ticks);
                }
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
        }
    }
}
