using System;
using System.IO;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using Perrinn424.TelemetryLapSystem;
using UnityEngine;

namespace Perrinn.Drive424.EditorTools
{
    public class Drive424ReferenceTests
    {
        [Serializable] class SetupRelease {public Drive424Competition competition;}
        [Test] public void PermittedCustomReferenceRetainsItsAppliedSetupEvidence()
        {
            string path=Environment.GetEnvironmentVariable("DRIVE424_SETUP_REFERENCE_PROOF");
            if(string.IsNullOrEmpty(path))Assert.Ignore("Set DRIVE424_SETUP_REFERENCE_PROOF for the native setup package.");
            string json=File.ReadAllText("Tools/Drive424Release/release.json");
            var official=JsonUtility.FromJson<SetupRelease>(json).competition;
            var session=new Drive424LapSession {trackId="nordschleife",competition=new Drive424Competition {
                id=new string('a',64),setupFingerprint=new string('b',64),setupJson=official.setupJson}};
            byte[] bytes=File.ReadAllBytes(path);
            string hash;
            using(var sha=System.Security.Cryptography.SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            var lap=Drive424ReferenceLap.Read(path,hash,session);
            try {Assert.That(lap.Count,Is.EqualTo(3));Assert.That(lap.lapTime,Is.EqualTo(2));}
            finally {UnityEngine.Object.DestroyImmediate(lap);}
            var changed=JsonUtility.FromJson<Drive424OfficialSetup>(official.setupJson);
            changed.runtimeSetup.frontFlapAngleDRS+=1;session.competition.setupJson=JsonUtility.ToJson(changed);
            Assert.Throws<InvalidDataException>(()=>Drive424ReferenceLap.Read(path,hash,session));
        }
        [Test] public void NativePackageConvertsUnitsAndRetainsMeasuredTiming()
        {
            string path = Environment.GetEnvironmentVariable("DRIVE424_REFERENCE_PROOF");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("Set DRIVE424_REFERENCE_PROOF to the native fixture.");
            Assert.IsTrue(File.Exists(path), "Native package proof is required.");
            string hash;
            using (var sha = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
            var session = new Drive424LapSession { trackId = "nordschleife", competition = new Drive424Competition { id = new string('a',64), setupFingerprint = new string('b',64) } };
            var result = Drive424ReferenceLap.Read(path, hash, session);
            Assert.AreEqual(3, result.Count); Assert.AreEqual(10f, result[0].speed); Assert.AreEqual(50f,result[0].throttle);
            Assert.AreEqual(37.5f,result[1].drsPosition); Assert.AreEqual(100f,result[2].drsPosition);
            Assert.AreEqual(18.75f,Sample.Lerp(result[0],result[1],.5f).drsPosition);
            Assert.AreEqual(2f,result.lapTime); Assert.AreEqual(.5f,result.TimeAt(0,1,.5f));
            Assert.Throws<InvalidDataException>(() => Drive424ReferenceLap.Read(path, new string('0',64), session));
            byte[] bytes=File.ReadAllBytes(path);int offset=12+BitConverter.ToInt32(bytes,8);
            Buffer.BlockCopy(BitConverter.GetBytes(.25f),0,bytes,offset+12*4,4);
            Buffer.BlockCopy(BitConverter.GetBytes(.75f),0,bytes,offset+13*4,4);
            string temporary=System.IO.Path.GetTempFileName();
            try {
                File.WriteAllBytes(temporary,bytes);
                string changedHash;
                using(var sha=System.Security.Cryptography.SHA256.Create()) changedHash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                var controls=Drive424ReferenceLap.Read(temporary,changedHash,session);
                Assert.AreEqual(50f,controls[0].throttle);Assert.AreEqual(25f,controls[0].brake);Assert.AreEqual(75f,controls[0].drsPosition);
                UnityEngine.Object.DestroyImmediate(controls);
            }finally { File.Delete(temporary); }
            session.competition.id = new string('f',64);
            Assert.Throws<InvalidDataException>(() => Drive424ReferenceLap.Read(path, hash, session));
            UnityEngine.Object.DestroyImmediate(result);
        }
        [Serializable] class FallbackHeader { public string targetCompetitionId, trackId; public int count; public float lapTime; }
        [Test] public void ApprovedLegacyReferenceRetainsQuaternionAndControlUnits()
        {
            string path = Environment.GetEnvironmentVariable("DRIVE424_LEGACY_REFERENCE_PROOF");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("Set DRIVE424_LEGACY_REFERENCE_PROOF for the original legacy-reference proof.");
            byte[] bytes = File.ReadAllBytes(path); int size = BitConverter.ToInt32(bytes,8);
            var header = JsonUtility.FromJson<FallbackHeader>(System.Text.Encoding.UTF8.GetString(bytes,12,size));
            string hash;
            using(var sha=System.Security.Cryptography.SHA256.Create()) hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            var session=new Drive424LapSession { trackId=header.trackId,competition=new Drive424Competition {id=header.targetCompetitionId} };
            var result=Drive424ReferenceLap.Read(path,hash,session);
            Assert.AreEqual(header.count,result.Count);Assert.AreEqual(header.lapTime,result.lapTime);
            int offset=12+size;
            for(int i=0;i<result.Count;i++) {
                var sample=result[i];int row=offset+i*64;
                Assert.AreEqual(BitConverter.ToSingle(bytes,row+12*4),sample.throttle);
                Assert.AreEqual(BitConverter.ToSingle(bytes,row+13*4),sample.brake);
                Assert.AreEqual(BitConverter.ToSingle(bytes,row+14*4),sample.drsPosition);
                Assert.AreEqual(BitConverter.ToSingle(bytes,row+9*4),sample.rotation.w);
            }
            session.trackId="silverstone";
            Assert.Throws<InvalidDataException>(()=>Drive424ReferenceLap.Read(path,hash,session));
            UnityEngine.Object.DestroyImmediate(result);
        }
        [Serializable] class ReferenceHeader { public TelemetryLapMetadata recording; }
        [Test] public void RecordedPackageRetainsEveryContinuousDrsPosition()
        {
            string path = Environment.GetEnvironmentVariable("DRIVE424_RECORDED_PACKAGE_PROOF");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("Set DRIVE424_RECORDED_PACKAGE_PROOF for the private recorded-lap proof.");
            byte[] bytes = File.ReadAllBytes(path);
            int size = BitConverter.ToInt32(bytes, 8);
            var metadata = JsonUtility.FromJson<ReferenceHeader>(System.Text.Encoding.UTF8.GetString(bytes, 12, size)).recording;
            string hash;
            using (var sha = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            var session = new Drive424LapSession { trackId = metadata.trackId,
                competition = new Drive424Competition { id = metadata.competitionId, setupFingerprint = metadata.setupFingerprint } };
            var result = Drive424ReferenceLap.Read(path, hash, session);
            try {
                int partial = 0;
                Assert.AreEqual(metadata.count, result.Count);
                for (int i = 0; i < result.Count; i++) {
                    float expected = BitConverter.ToSingle(bytes, 12 + size + (i * 15 + 13) * 4) * 100f;
                    Assert.AreEqual(expected, result[i].drsPosition, .00001f, "DRS position at sample " + i);
                    if (expected > 0 && expected < 100) partial++;
                }
                Assert.Greater(partial, 0, "The proof must include intermediate DRS positions.");
            } finally { UnityEngine.Object.DestroyImmediate(result); }
        }
        [Test] public void NonuniformTimingAndLegacyAssetsUseTheirRespectiveClocks()
        {
            var lap = ScriptableObject.CreateInstance<RecordedLap>();
            lap.samples = new System.Collections.Generic.List<Sample> { new Sample(),new Sample(),new Sample() };
            lap.frequency=1;lap.lapTime=2;lap.sampleTimes=new System.Collections.Generic.List<float>{0,.8f,1.9f};
            Assert.AreEqual(.4f,lap.TimeAt(0,1,.5f),.0001f);Assert.AreEqual(1.95f,lap.TimeAt(2,0,.5f),.0001f);
            lap.sampleTimes=null;Assert.AreEqual(.5f,lap.TimeAt(0,1,.5f));UnityEngine.Object.DestroyImmediate(lap);
        }
    }
}
