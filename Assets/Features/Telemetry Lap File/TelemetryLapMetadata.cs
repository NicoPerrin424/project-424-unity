using UnityEngine;

namespace Perrinn424.TelemetryLapSystem
{
    [System.Serializable]
    public class TelemetryLapMetadata
    {
        // Version 2 adds local provenance; it is evidence, not server attestation.
        public string sessionId, lapId, accountUid, trackId, releaseId, competitionId, setupFingerprint;
        public string recordedLocalDate, csvSha256;
        public int utcOffsetMinutes;
        public int towVersion, towCount;
        public float towPeak;
        public int collisionVersion;
        public bool collisionObserved;
        public long csvBytes;
        public bool valid, autopilotUsed, officialSetupOnly, eligible;
        public bool permittedSetupOnly;
        public Perrinn.Drive424.Drive424LapSetup setupSnapshot;
        public string appliedSetupFingerprint;
        public bool[] validSectors;
        public Drive424ContentIdentity contentVersions;
        public string trackName;
        public int fileFormatVersion;
        public int frequency;
        public int lapIndex;
        public float lapTime;
        public bool completed;
        public float completedSectors;
        public float[] sectorsTime;
        public string[] headers;
        public string[] headerUnits;
        public string [] channels;
        public float [] channelsFrequency;
        public int count;
        public string csvFile;
        public long timeStamp;
        public bool ideal;
        public string[] idealSectorOrigin;


        public TelemetryLapMetadata Copy()
        {
            return JsonUtility.FromJson<TelemetryLapMetadata>(JsonUtility.ToJson(this));
        }
    } 
}
