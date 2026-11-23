using System;
using System.IO;
using System.Text.RegularExpressions;
using Perrinn.Drive424;
using UnityEngine;

namespace Perrinn424.TelemetryLapSystem
{
    [Serializable]
    public sealed class Drive424LapSession
    {
        public int schemaVersion;
        public string sessionId, accountUid, trackId, releaseId;
        public Drive424Competition competition;
        public Drive424ContentIdentity contentVersions;
        public static Drive424LapSession Current { get; private set; }
        public bool HasContentVersions => contentVersions != null
            && Hex(contentVersions.circuit?.id, 64) && Hex(contentVersions.carModel?.id, 64) && Hex(contentVersions.carSettings?.id, 64);
        public static void Clear() { Current = null; }

        public static void Load(string path, string expectedHash)
        {
            Clear();
            if (string.IsNullOrEmpty(path)) return; // Older releases remain driveable, without eligibility.
            if (!File.Exists(path) || new FileInfo(path).Length > 16384)
                throw new InvalidDataException("Invalid recording session.");
            string json = File.ReadAllText(path);
            if (Drive424Competition.Hash(json) != expectedHash) throw new InvalidDataException("Recording session verification failed.");
            var value = JsonUtility.FromJson<Drive424LapSession>(json);
            // JsonUtility can materialize null inline objects. Schema 2 is always local-only.
            if (value != null && value.schemaVersion == 2) value.competition = null;
            if (value == null || (value.schemaVersion != 1 && value.schemaVersion != 2) || !Hex(value.sessionId, 32)
                || value.accountUid == null || !Regex.IsMatch(value.accountUid, "^[A-Za-z0-9_-]{1,128}$")
                || value.accountUid.StartsWith("perrinn-key-v1-") || !Hex(value.releaseId, 20)
                || value.trackId == null || value.trackId.Length > 64 || !Regex.IsMatch(value.trackId, "^[a-z0-9]+(?:-[a-z0-9]+)*$")
                || (value.schemaVersion == 1 && value.competition == null)
                || (value.competition != null && value.trackId != value.competition.trackId))
                throw new InvalidDataException("Invalid recording session identity.");
            if (value.competition != null) value.competition.Validate();
            Current = value;
        }

        public static string DirectoryForDay(DateTimeOffset instant)
        {
            return Path.Combine(FolderManager.RootFolder, "Drive424", instant.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }
        static bool Hex(string value, int length) => value != null && Regex.IsMatch(value, "^[a-f0-9]{" + length + "}$");
    }

    [Serializable] public sealed class Drive424ContentIdentity
    {
        public Drive424ContentVersion circuit, carModel, carSettings;
    }
    [Serializable] public sealed class Drive424ContentVersion { public string id, publishedAt; }

    // Latched for the whole lap, including assistance that was switched off before finishing.
    public sealed class Drive424LapEligibility
    {
        public bool AutopilotUsed { get; private set; }
        public bool OfficialSetupOnly { get; private set; }
        public bool PermittedSetupOnly { get; private set; }
        public bool CollisionObserved { get; private set; }
        public bool CollisionDataAvailable { get; private set; }
        public bool Started { get; private set; }
        public void Begin(bool autopilot, bool official, bool detectingContact) => Begin(autopilot,official,detectingContact,official);
        public void Begin(bool autopilot, bool official, bool detectingContact,bool permitted)
        {
            Started = true;
            AutopilotUsed = false;
            OfficialSetupOnly = true;
            PermittedSetupOnly = permitted;
            CollisionObserved = false;
            CollisionDataAvailable = detectingContact;
            Observe(autopilot, official, permitted);
        }
        public void ObserveCollision()
        {
            if (Started) CollisionObserved = true;
        }
        public void ObserveCollisionCoverage(bool detectingContact)
        {
            CollisionDataAvailable &= detectingContact;
        }
        public void Observe(bool autopilot, bool official) => Observe(autopilot,official,official);
        public void Observe(bool autopilot, bool official,bool permitted)
        {
            if (!Started) return;
            AutopilotUsed |= autopilot; OfficialSetupOnly &= official; PermittedSetupOnly &= permitted;
        }
        public bool Qualifies(bool completed, bool valid, bool ideal, bool provenance, int count, float seconds)
        {
            return Started && completed && valid && !ideal && provenance && !AutopilotUsed && PermittedSetupOnly
                && CollisionDataAvailable && !CollisionObserved && count >= 2 && count <= 180000 && seconds > 0 && seconds <= 1800;
        }
    }
}
