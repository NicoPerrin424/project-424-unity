using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424Competition
    {
        public int schemaVersion = 1;
        public string trackId, physicsRevision, setupRevision, geometryRevision, timingRevision;
        public string setupJson, setupFingerprint, id;

        public string Identity()
        {
            return Hash(string.Join("\n", "drive424-competition-v1", trackId, physicsRevision,
                setupRevision, geometryRevision, timingRevision, setupFingerprint));
        }

        public void Validate()
        {
            if (schemaVersion != 1 || (trackId == null || trackId.Length > 64 || !Regex.IsMatch(trackId, "^[a-z0-9]+(?:-[a-z0-9]+)*$"))
                || !Revision(physicsRevision) || !Revision(setupRevision) || !Revision(geometryRevision)
                || !Revision(timingRevision) || string.IsNullOrEmpty(setupJson) || setupJson.Length > 4096
                || Hash(setupJson) != setupFingerprint || Identity() != id)
                throw new InvalidDataException("Invalid competition definition.");
            JsonUtility.FromJson<Drive424OfficialSetup>(setupJson).Validate();
        }

        static bool Revision(string value) => value != null && Regex.IsMatch(value, "^[A-Za-z0-9_-]{1,64}$");
        public static string Hash(string value)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }
    }

    [Serializable]
    public sealed class Drive424OfficialSetup
    {
        public Perrinn424.Perrinn424RuntimeSetup.Setup runtimeSetup;
        public float reverseGearLimiter;
        public void Validate()
        {
            if (runtimeSetup == null || typeof(Perrinn424.Perrinn424RuntimeSetup.Setup).GetFields()
                .Where(field => field.FieldType == typeof(float)).Any(field => float.IsNaN((float)field.GetValue(runtimeSetup)) || float.IsInfinity((float)field.GetValue(runtimeSetup)))
                || float.IsNaN(reverseGearLimiter) || reverseGearLimiter < 0 || reverseGearLimiter > 1)
                throw new InvalidDataException("Invalid official setup.");
        }
    }
}
