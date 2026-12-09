using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424SetupMailboxTests
    {
        [Test] public void SharedCounterRetainsTheMachineOriginInsteadOfMonoProcessUptime()
        {
            long frequency=10000000, ticks=864001600000L;
            long shared=Drive424LocalClock.FromCounter(ticks,frequency);
            Assert.That(shared,Is.EqualTo(86400160));
            Assert.That(shared,Is.GreaterThan(16000+1000),"A process-relative 16-second timer cannot validate this machine timestamp");
            Assert.That(Drive424LocalClock.FromCounter(long.MaxValue,10000000),Is.EqualTo(long.MaxValue/10000));
            Assert.Throws<ArgumentOutOfRangeException>(()=>Drive424LocalClock.FromCounter(1,0));
        }
        [TestCase(-1)] [TestCase(2000)] [TestCase(28800001)]
        public void SharedClockStillRejectsExpiredFutureOrExtendedContexts(int invalid)
        {
            string directory=Path.Combine(Path.GetTempPath(),"drive424-mailbox-expiry-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            var root=new GameObject("Setup expiry test");root.SetActive(false);
            try {
                long now=Drive424LocalClock.Milliseconds;
                long started=invalid==-1?now-28800001:invalid==2000?now+2000:now;
                long expires=started+(invalid==28800001?28800001:28800000);
                string json="{\"version\":1,\"accountUid\":\"driver\",\"sessionId\":\""+new string('a',32)+"\",\"startedMonotonicMs\":"+started+",\"expiresMonotonicMs\":"+expires+"}";
                string file=Path.Combine(directory,"context.json");File.WriteAllText(file,json);
                Assert.Throws<InvalidDataException>(()=>Drive424SetupMailbox.Attach(root,file,Drive424Competition.Hash(json),"driver"));
            } finally {UnityEngine.Object.DestroyImmediate(root);Directory.Delete(directory,true);}
        }
        [Serializable] class Identity {public string id;}
        [Test] public void SaveIsSingleFlightAndCanAtomicallyReplaceAnAcknowledgedRequest()
        {
            string directory=Path.Combine(Path.GetTempPath(),"drive424-mailbox-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            var root=new GameObject("Setup mailbox test");root.SetActive(false);
            try {
                long started=Perrinn.Drive424.Drive424LocalClock.Milliseconds;
                string json="{\"version\":1,\"accountUid\":\"driver\",\"sessionId\":\""+new string('a',32)+"\",\"startedMonotonicMs\":"+started+",\"expiresMonotonicMs\":"+(started+28800000)+"}";
                string context=Path.Combine(directory,"context.json");File.WriteAllText(context,json);
                Assert.Throws<InvalidDataException>(()=>Drive424SetupMailbox.Attach(root,context,"wrong","driver"));
                Assert.Throws<InvalidDataException>(()=>Drive424SetupMailbox.Attach(root,context,Drive424Competition.Hash(json),"other"));
                Drive424SetupMailbox.Attach(root,context,Drive424Competition.Hash(json),"driver");
                var bridge=root.GetComponent<Drive424SetupMailbox>();
                var setup=new Drive424UserSetupData {schemaVersion=1,modelRevision=1,flap=2.5f,brake=67,drive=50,regen=67,throttle=1.6f,pedal=1,overrunTorque=-350,overrunBalance=12,hydraulicGain=100};
                bridge.Save(setup,"sage");Assert.That(bridge.Pending,Is.True);
                string path=Path.Combine(directory,"request.json"),first=File.ReadAllText(path);
                string id=JsonUtility.FromJson<Identity>(first).id;
                bridge.Save(setup,"blue");Assert.That(File.ReadAllText(path),Is.EqualTo(first));
                File.WriteAllText(Path.Combine(directory,"result.json"),"{\"id\":\""+id+"\",\"state\":\"saved\"}");
                typeof(Drive424SetupMailbox).GetMethod("Update",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bridge,null);
                Assert.That(bridge.Pending,Is.False);Assert.That(bridge.Status,Is.EqualTo("Setup saved"));
                bridge.Save(setup,"blue");Assert.That(bridge.Pending,Is.True,bridge.Status);
                string second=File.ReadAllText(path);Assert.That(second,Does.Contain("blue"));
                Assert.That(JsonUtility.FromJson<Identity>(second).id,Is.Not.EqualTo(id));
            } finally {UnityEngine.Object.DestroyImmediate(root);Directory.Delete(directory,true);}
        }
    }
}
