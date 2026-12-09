using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424SetupMailboxTests
    {
        [Serializable] class Identity {public string id;}
        [Test] public void SaveIsSingleFlightAndCanAtomicallyReplaceAnAcknowledgedRequest()
        {
            string directory=Path.Combine(Path.GetTempPath(),"drive424-mailbox-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            var root=new GameObject("Setup mailbox test");root.SetActive(false);
            try {
                long started=(long)(Perrinn.Drive424.Drive424PairClient.Now*1000);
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
