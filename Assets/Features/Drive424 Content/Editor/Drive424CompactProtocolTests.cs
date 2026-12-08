using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;
public sealed class Drive424CompactProtocolTests
{
    static readonly byte[] Key=new byte[32];
    [Test] public void TimedTransportHasNoDrsOrRearLightPayload()
    {
        var state=new Drive424PairProtocol.State{sequence=1,slot=1,timed=true,rotation=Quaternion.identity,simulationRate=1};
        var sample=Drive424PairProtocol.Encode(state,Array.Empty<byte>(),Key,1);
        Assert.That(sample.Length,Is.EqualTo(120+32));Assert.That(sample[45],Is.EqualTo(1));
        var reply=new byte[120+24+32];Array.Copy(sample,reply,120);reply[2]=83;Drive424PairProtocol.Sign(reply,Key);
        Assert.That(Drive424PairProtocol.Decode(reply,Key,0,out var decoded,true),Is.True);

        reply[45]=2;Drive424PairProtocol.Sign(reply,Key);
        Assert.That(Drive424PairProtocol.Decode(reply,Key,0,out _,true),Is.False);
    }
    [Test] public void LiveSenderAlwaysUsesTheCompactTimedLayoutWithoutCapabilityProbes()
    {
        using var server=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));server.Client.ReceiveTimeout=1000;
        using var socket=new UdpClient();socket.Connect((IPEndPoint)server.Client.LocalEndPoint);
        var connection=(Drive424LiveConnection)FormatterServices.GetUninitializedObject(typeof(Drive424LiveConnection));
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        void Set(string name,object value)=>typeof(Drive424LiveConnection).GetField(name,flags).SetValue(connection,value);
        Set("socket",socket);Set("key",Key);Set("ticket",new byte[100]);Set("encryptedAppearance",Array.Empty<byte>());
        Set("peers",new Drive424PairClient[Drive424LiveConnection.Capacity]);
        Set("raceSends",new double[128]);
        Set("admission",new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),issuedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),slot=0});
        var send=typeof(Drive424LiveConnection).GetMethod("Send",flags);
        foreach(double now in new[]{1d,7d}) {
            send.Invoke(connection,new object[]{new Drive424PairProtocol.State{rotation=Quaternion.identity},now,false});
            IPEndPoint endpoint=null;var bytes=server.Receive(ref endpoint);
            Assert.That(bytes[45],Is.EqualTo(1));Assert.That(bytes.Length,Is.EqualTo(120+10*12+100+32));
            Assert.That(Drive424PairProtocol.Verify(bytes,Key),Is.True);
        }
    }
}
