using System;
using System.IO;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
public sealed class Drive424RecordingTests
{
    // Produced by the server encoder: two slots, a named driver/avatar and one bot.
    const string Fixture = "RDRSMeQBAAB7InZlcnNpb24iOjEsImlkIjoiYmJiYmJiYmJiYmJiYmJiYmJiYmJiYmJiYmJiYmJiYmIiLCJ0cmFja0lkIjoic2lsdmVyc3RvbmUiLCJzdGFydGVkQXQiOjE4MDAwMDAwMDAwMDAsImVuZGVkQXQiOjE4MDAwMDAwMDEwMDAsImRyaXZlcnMiOlt7ImlkIjoiYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhIiwic2xvdCI6MCwiYWNjb3VudFVpZCI6InRlc3QtZHJpdmVyIiwibmFtZSI6Ik5pY28iLCJhdmF0YXIiOiJodHRwczovL3N0b3JhZ2UuZ29vZ2xlYXBpcy5jb20vZXhhbXBsZS9hdmF0YXIuanBnIiwiY29sb3VySWQiOiJibHVlIiwiYm90IjpmYWxzZX0seyJpZCI6ImNjY2NjY2NjY2NjY2NjY2NjY2NjY2NjYyIsInNsb3QiOjEsImFjY291bnRVaWQiOiIiLCJuYW1lIjoiUmVwbGF5IGJvdCIsImF2YXRhciI6bnVsbCwiY29sb3VySWQiOiJ3aGl0ZSIsImJvdCI6dHJ1ZX1dLCJhY3Rpdml0eSI6W3sic2Vjb25kIjowLCJjYXJzIjoyLCJjbG9zZSI6MS42fV19CgAAAAEAAAAAAAAAAABZQArXIzwAAIA/AAAAAAAAgD8AAAAAAAAAAAAAAAAAAAAAAACAPwAAIEEAAAAAAAAAAAAAAAAAAAAAAAAAAAAA4RAAAAIAAAAAAAAAAAAAAAAACwABAAEAAAAAAAAAAABZQArXIzwAAIA/AAAgQQAAgD8AAAAAAAAAAAAAAAAAAAAAAACAPwAAIEEAAAAAAAAAAAAAAAAAAAAAAAAAAAAA4RAAAAIAAAAAAAAAAAAAAAAA";
    [Test] public void SavedDiagnosticFieldsRemainReadableWithoutRewritingThemIntoNewSamples()
    {
        const string saved = "{\"kind\":\"sample\",\"t\":12.5,\"collisionVisualSolid\":true,\"collisionConfidence\":0.75}";
        var sample = JsonUtility.FromJson<Drive424PairCapture.Sample>(saved);
        Assert.That(sample.t, Is.EqualTo(12.5));
        Assert.That(sample.collisionConfidence, Is.EqualTo(.75f));
        var current = JsonUtility.ToJson(sample);
        Assert.That(current, Does.Not.Contain("collisionVisualSolid"));
        Assert.That(JsonUtility.FromJson<Drive424PairCapture.Sample>(current).t, Is.EqualTo(sample.t));
    }
    [Test] public void ServerBinaryFormatPreservesIdentityBotPaintControlsAndMotion()
    {
        var data=Drive424RecordingData.Decode(Convert.FromBase64String(Fixture),"silverstone");
        Assert.That(data.Frames.Length,Is.EqualTo(2));Assert.That(data.Header.drivers.Length,Is.EqualTo(2));
        Assert.That(data.Header.drivers[0].Presentation.accountUid,Is.EqualTo("test-driver"));
        Assert.That(data.Header.drivers[0].Presentation.displayName,Is.EqualTo("Nico"));
        Assert.That(data.Header.drivers[0].Presentation.avatarUrl,Is.EqualTo("https://storage.googleapis.com/example/avatar.jpg"));
        Assert.That(data.Header.drivers[0].colourId,Is.EqualTo("blue"));
        Assert.That(data.Header.drivers[1].bot,Is.True);Assert.That(data.Header.drivers[1].slot,Is.EqualTo(1));
        Assert.That(data.Frames[1].state.position.x,Is.EqualTo(10));Assert.That(data.Frames[0].state.throttle,Is.EqualTo(4321));
        Assert.That(data.Frames[0].state.gear,Is.EqualTo(2));Assert.That(data.Frames[0].state.replayBot,Is.True);
    }
    [Test] public void RecordedBotLaunchBlendReachesTheSharedAudioStateAndLegacyFramesStayValid()
    {
        var bytes=Convert.FromBase64String(Fixture);int offset=8+BitConverter.ToInt32(bytes,4);
        var old=Drive424RecordingData.Decode(bytes,"silverstone");
        Assert.That(old.Frames[0].state.botBlending,Is.False);Assert.That(old.Frames[1].state.botBlending,Is.False);
        bytes[offset+96+85]=1;
        var data=Drive424RecordingData.Decode(bytes,"silverstone");
        Assert.That(data.Frames[0].state.botBlending,Is.False,"Human tyre audio is unchanged");
        Assert.That(data.Frames[1].state.botBlending,Is.True,"The recorded flag must reach the existing shared bot audio gate");
        using(var peer=Drive424PairClient.CreateRecordingPeer()) {
            Assert.That(peer.AcceptRecording(data.Frames[1].state,Drive424PairClient.Now,0),Is.True);
            Assert.That(peer.Latest.botBlending,Is.True);
        }
        bytes[offset+96+85]=2;
        Assert.Throws<InvalidDataException>(()=>Drive424RecordingData.Decode(bytes,"silverstone"));
        bytes[offset+96+85]=0;bytes[offset+85]=1;
        Assert.Throws<InvalidDataException>(()=>Drive424RecordingData.Decode(bytes,"silverstone"),"Human recordings cannot request bot-only audio blending");
    }
    [Test] public void OptionalConfirmedRaceStartsRemainBackwardCompatibleAndBounded()
    {
        var bytes=Convert.FromBase64String(Fixture);int length=BitConverter.ToInt32(bytes,4);
        var header=JsonUtility.FromJson<Drive424RecordingData.Metadata>(System.Text.Encoding.UTF8.GetString(bytes,8,length));
        Assert.That(header.raceStarts,Is.Null);
        byte[] WithStarts(long[] starts) {
            header.raceStarts=starts;var json=System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(header));
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream)) {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("D4R1"));writer.Write(json.Length);writer.Write(json);
                writer.Write(bytes,8+length,bytes.Length-8-length);return stream.ToArray();
            }
        }
        Assert.That(Drive424RecordingData.Decode(WithStarts(new[]{header.startedAt}),"silverstone").Header.raceStarts,Is.EqualTo(new[]{header.startedAt}));
        Assert.Throws<InvalidDataException>(()=>Drive424RecordingData.Decode(WithStarts(new[]{header.startedAt,header.startedAt}),"silverstone"));
        Assert.Throws<InvalidDataException>(()=>Drive424RecordingData.Decode(WithStarts(new[]{header.endedAt}),"silverstone"));
    }
    [Test] public void DecoderRejectsCorruptOversizedAndWrongCircuitRecordings()
    {
        var bytes=Convert.FromBase64String(Fixture);
        Assert.Throws<InvalidDataException>(()=>Drive424RecordingData.Decode(bytes,"le-mans"));
        Assert.Throws<InvalidDataException>(()=>Drive424RecordingData.Decode(new byte[2*1024*1024+1],"silverstone"));
        int offset=8+BitConverter.ToInt32(bytes,4)+24;
        Array.Copy(BitConverter.GetBytes(float.NaN),0,bytes,offset,4);
        Assert.Throws<InvalidDataException>(()=>Drive424RecordingData.Decode(bytes,"silverstone"));
    }
    [Test] public void PlaybackPermissionCannotRedirectCredentialsOrOutliveItsScope()
    {
        var access=new Drive424RecordingAccess { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),version=1,accountUid="driver",trackId="silverstone",token="signed.permission",
            expiresAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+10000,
            indexUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex",
            chunkUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk"};
        Assert.That(access.Valid,Is.True);access.chunkUrl="https://example.com";Assert.That(access.Valid,Is.False);
        access.chunkUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk";
        access.expiresAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-1;Assert.That(access.Valid,Is.False);
    }
    [Test] public void ALaunchKeepsItsReadCeilingsAcrossMultipleReplayVisits()
    {
        var access=new Drive424RecordingAccess();
        for(int i=0;i<64;i++)Assert.That(access.TakeIndexRead(),Is.True);
        Assert.That(access.TakeIndexRead(),Is.False);
        for(int i=0;i<512;i++)Assert.That(access.TakeChunkRead(),Is.True);
        Assert.That(access.TakeChunkRead(),Is.False);
        for(int i=0;i<320;i++)Assert.That(access.TakeAvatarRead(),Is.True);
        Assert.That(access.TakeAvatarRead(),Is.False);
    }
    [Test] public void RecordedSnapshotsCanBePositionedWhilePausedWithoutAConnection()
    {
        float original=Time.timeScale;
        using(var peer=Drive424PairClient.CreateRecordingPeer())try {
            Time.timeScale=0;
            var state=Drive424RecordingData.Decode(Convert.FromBase64String(Fixture),"silverstone").Frames[0].state;
            Assert.That(peer.AcceptRecording(state,Drive424PairClient.Now,.01),Is.True);
            Assert.That(peer.Latest.position.y,Is.EqualTo(1));Assert.That(peer.LatestTimeAnchor.valid,Is.True);
            Assert.That(peer.Clock.Ready,Is.False);
        }finally {Time.timeScale=original;}
    }
}
