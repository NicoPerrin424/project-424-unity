using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;
public sealed class Drive424LiveClockTests
{
    [UnityTest] public IEnumerator TwoNormalClientsAcquireAndReacquireThroughAuthenticatedLoopback()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Spa Scene.unity");yield return new EnterPlayMode();yield return null;yield return null;
        var car=Object.FindObjectsOfType<Perrinn424CarController>().First(c=>c.gameObject.scene.name=="424 Spa Scene");car.paused=true;
        bool logs=LogAssert.ignoreFailingMessages;LogAssert.ignoreFailingMessages=true;
        var key=Enumerable.Repeat((byte)8,32).ToArray();var peers=new Drive424PairClient[2];var destinations=new IPEndPoint[2];
        var rows=new List<string>{"seconds,phase,client,ready,offsetMs,rttMs,sent,accepted,rejected"};
        try {
            using(var relay=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))) {
                for(int slot=0;slot<2;slot++) {
                    long utc=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    peers[slot]=new Drive424PairClient(new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),version=1,protocol="D4P1",slot=slot,accountUid="offline-synthetic",sessionId=new string('a',32),trackId="spa-francorchamps",host="34.153.161.55",port=42486,issuedAt=utc,expiresAt=utc+Drive424PairAdmission.Lifetime,key=Convert.ToBase64String(key),ticket=Convert.ToBase64String(new byte[128])});
                    var field=typeof(Drive424PairClient).GetField("socket",BindingFlags.Instance|BindingFlags.NonPublic);
                    ((UdpClient)field.GetValue(peers[slot])).Dispose();
                    var socket=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));socket.Connect((IPEndPoint)relay.Client.LocalEndPoint);
                    field.SetValue(peers[slot],socket);destinations[slot]=(IPEndPoint)socket.Client.LocalEndPoint;
                }
                double begin=Drive424PairClient.Now;int frames=0,forwarded=0;bool ready=false,reacquired=false,reset=false;
                while(Drive424PairClient.Now-begin<5 && frames++<2500) {
                    double elapsed=Drive424PairClient.Now-begin;
                    if(elapsed>=2.5 && !reset) {
                        foreach(var peer in peers)peer.Clock.Reset();reset=true;
                    }
                    // Different execution work before each real client's polling/sending.
                    System.Threading.Thread.Sleep(frames%5==0?9:2);peers[0].Step(car);
                    System.Threading.Thread.Sleep(frames%7==0?6:1);peers[1].Step(car);
                    int drained=0;
                    while(relay.Available>0 && drained++<16) {
                        IPEndPoint sender=null;var packet=relay.Receive(ref sender);
                        Assert.That(Drive424PairProtocol.Verify(packet,key),Is.True);
                        int slot=packet[44];if(packet[4]!=0)continue;
                        var forwardedPacket=new byte[Drive424PairProtocol.TimedHeader+32];
                        Array.Copy(packet,forwardedPacket,Drive424PairProtocol.TimedHeader);
                        forwardedPacket[4]=1;forwardedPacket[5]=forwardedPacket[6]=0;
                        Drive424PairProtocol.Sign(forwardedPacket,key);
                        relay.Send(forwardedPacket,forwardedPacket.Length,destinations[1-slot]);forwarded++;
                    }
                    if(elapsed>1.5 && elapsed<2.4)ready|=peers.All(p=>p.Clock.Ready);
                    if(elapsed>3.8)reacquired|=peers.All(p=>p.Clock.Ready);
                    for(int n=0;n<2;n++)rows.Add(string.Join(",",elapsed.ToString("R",System.Globalization.CultureInfo.InvariantCulture),reset?"reacquired":"startup",n,peers[n].Clock.Ready?1:0,((peers[n].Clock.Offset)*1000).ToString("R",System.Globalization.CultureInfo.InvariantCulture),(peers[n].Clock.RoundTrip*1000).ToString("R",System.Globalization.CultureInfo.InvariantCulture),peers[n].SentCount,peers[n].AcceptedCount,peers[n].RejectedCount));
                    yield return null;
                }
                Assert.That(ready,Is.True);Assert.That(reacquired,Is.True);Assert.That(forwarded,Is.LessThanOrEqualTo(202));
                foreach(var peer in peers) {
                    Assert.That(peer.SentCount,Is.InRange(70,101));Assert.That(peer.AcceptedCount,Is.GreaterThan(65));
                    Assert.That(peer.RejectedCount,Is.Zero);Assert.That(peer.DrainLimitHits,Is.Zero);
                    Assert.That(Math.Abs(peer.Clock.Offset),Is.LessThan(.008),"Same-machine clock offset under asymmetric polling remains bounded");
                }
            }
        } finally {
            foreach(var peer in peers)peer?.Dispose();car.paused=false;LogAssert.ignoreFailingMessages=logs;
            string output=Environment.GetEnvironmentVariable("LIVE_TIMING_OUTPUT");
            if(!string.IsNullOrEmpty(output))System.IO.File.WriteAllLines(System.IO.Path.Combine(output,"udp-clients.csv"),rows);
        }
        yield return new ExitPlayMode();
    }
    [UnityTearDown] public IEnumerator Leave(){if(Application.isPlaying)yield return new ExitPlayMode();}
}
