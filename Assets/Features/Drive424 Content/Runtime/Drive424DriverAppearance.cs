using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424AppearanceData
    {
        public int version;
        public string accountUid, displayName, colourId;
        public Drive424UserSetupData carSetup;
        public static readonly string[] ColourIds = { "white", "silver", "blue", "teal", "sage", "gold", "sand", "coral", "lilac" };
        static readonly string[] Hex = { "#D9DEE3", "#BAC2CB", "#97B5D1", "#96C6C2", "#B4C89D", "#D9B765", "#D4B79B", "#D9A093", "#B8A4CD" };

        public Color Paint
        {
            get { int index = Array.IndexOf(ColourIds, colourId); Color value; if (index < 0 || !ColorUtility.TryParseHtmlString(Hex[index], out value)) throw new InvalidDataException("Invalid car colour."); return value; }
        }

        public static Drive424AppearanceData Read(string path, string expected, string owner)
        {
            if (string.IsNullOrEmpty(path)) return null; // Legacy launches retain their existing presentation.
            if (string.IsNullOrEmpty(expected) || !File.Exists(path) || new FileInfo(path).Length > 68 * 1024) throw new InvalidDataException("Invalid driver appearance.");
            var bytes = File.ReadAllBytes(path);
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant() != expected) throw new InvalidDataException("Driver appearance verification failed.");
            var data = JsonUtility.FromJson<Drive424AppearanceData>(System.Text.Encoding.UTF8.GetString(bytes));
            if (data == null || data.version != 1 || string.IsNullOrEmpty(owner) || data.accountUid != owner
                || string.IsNullOrWhiteSpace(data.displayName) || new System.Globalization.StringInfo(data.displayName).LengthInTextElements > 100
                || data.displayName.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029') || !ColourIds.Contains(data.colourId)) throw new InvalidDataException("Invalid driver presentation.");
            data.carSetup?.Validate();
            return data;
        }
    }

    public static class Drive424CarPaint
    {
        public static void ApplyRemote(GameObject car, Drive424TrafficDriver driver)
        {
            string colour = driver?.colourId;
            if (!Drive424AppearanceData.ColourIds.Contains(colour)) colour = "white";
            Apply(car, colour);
            car.AddComponent<Drive424DriverLabel>().Initialize(car.transform,
                new Drive424AppearanceData { displayName = driver?.displayName ?? "Driver", colourId = colour });
        }

        // Only the explicitly authored paint material changes; shared material assets stay intact.
        public static int Apply(GameObject car, string colourId)
        {
            var data = new Drive424AppearanceData { colourId = colourId };
            var paint = data.Paint; int changed = 0;
            foreach (var renderer in car.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if (!material || material.name != "CAD White" || !material.HasProperty("_Color")) continue;
                    var properties = new MaterialPropertyBlock(); renderer.GetPropertyBlock(properties, i);
                    // A cloned car can carry the local driver's paint override, including when the opponent chose white.
                    if (colourId != "white" || !properties.isEmpty) {
                        properties.SetColor("_Color", colourId == "white" ? material.GetColor("_Color") : paint);
                        renderer.SetPropertyBlock(properties, i);
                    }
                    changed++;
                }
            }
            return changed;
        }
    }
}
