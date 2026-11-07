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
