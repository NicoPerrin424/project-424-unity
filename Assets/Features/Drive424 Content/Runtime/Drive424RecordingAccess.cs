using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424RecordingAccess
    {
        public int version;
        public string accountUid, trackId, token, indexUrl, chunkUrl;
        public long expiresAt, serverTime;
        [NonSerialized] Drive424ServerClock clock;
        public long Now => (clock ?? (clock = new Drive424ServerClock(serverTime))).Now;
        public void AnchorTime(long sample, double started) { serverTime = sample; clock = new Drive424ServerClock(sample, started); }
        public static Drive424RecordingAccess Current { get; private set; }
        int indexReads,chunkReads,avatarReads;
        public bool TakeIndexRead()=>++indexReads<=64;
        public bool TakeChunkRead()=>++chunkReads<=512;
        public bool TakeAvatarRead()=>++avatarReads<=320;
        public bool Valid => version == 1 && !string.IsNullOrEmpty(accountUid) && accountUid.Length <= 128
            && (trackId == "nordschleife" || trackId == "silverstone" || trackId == "le-mans" || trackId == "spa-francorchamps")
            && expiresAt > Now
            && expiresAt <= Now + 28805000
            && !string.IsNullOrEmpty(token) && token.Length <= 1024
            && System.Text.RegularExpressions.Regex.IsMatch(token,"^[A-Za-z0-9_.-]+$")
            && indexUrl == "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex"
            && chunkUrl == "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk";
#if UNITY_EDITOR
        public static void SetEditorAccess(Drive424RecordingAccess access, string accountUid, string trackId)
        {
            if (access == null || !access.Valid || access.accountUid != accountUid || access.trackId != trackId)
                throw new InvalidDataException("Invalid Editor recording access.");
            Current = access;
        }
        public static void ClearEditorAccess(Drive424RecordingAccess access)
        {
            if (ReferenceEquals(Current, access)) Current = null;
        }
#endif
        public static IEnumerator Receive()
        {
            Current = null;
            string text = Environment.GetEnvironmentVariable("DRIVE424_REPLAY_PORT");
            string nonce = Environment.GetEnvironmentVariable("DRIVE424_REPLAY_NONCE");
            Environment.SetEnvironmentVariable("DRIVE424_REPLAY_PORT", null);
            Environment.SetEnvironmentVariable("DRIVE424_REPLAY_NONCE", null);
            if (text == null && nonce == null) yield break;
            if (!int.TryParse(text,out int port) || port < 1 || port > 65535 || nonce == null
                || !System.Text.RegularExpressions.Regex.IsMatch(nonce,"^[a-f0-9]{64}$")) yield break;
            double started = Drive424PairClient.Now;
            var task = Task.Run(() => {
                double deadline=Drive424PairClient.Now+10;
                using(var socket = new TcpClient(AddressFamily.InterNetwork)) {
                    var pending = socket.BeginConnect(IPAddress.Loopback,port,null,null);
                    using(pending.AsyncWaitHandle) if(!pending.AsyncWaitHandle.WaitOne(5000)) throw new IOException();
                    socket.EndConnect(pending);
                    using(var stream=socket.GetStream()) {
                        stream.ReadTimeout=5000;stream.WriteTimeout=1000;
                        var proof=Encoding.ASCII.GetBytes(nonce+"\n");stream.Write(proof,0,proof.Length);
                        var length=Read(stream,4,deadline);int size=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(length,0));
                        if(size<1 || size>4096)throw new IOException();
                        return Encoding.UTF8.GetString(Read(stream,size,deadline));
                    }
                }
            });
            while(!task.IsCompleted)yield return null;
            if(task.IsFaulted || task.IsCanceled)yield break;
            Drive424RecordingAccess access=null;
            try {access=JsonUtility.FromJson<Drive424RecordingAccess>(task.Result);}catch { }
            if(access!=null)access.AnchorTime(access.serverTime, started);
            if(access!=null && access.Valid)Current=access;
        }
        static byte[] Read(NetworkStream stream,int length,double deadline)
        {
            var bytes=new byte[length];int offset=0;
            while(offset<length){
                double remaining=deadline-Drive424PairClient.Now;if(remaining<=0)throw new TimeoutException();
                stream.ReadTimeout=Math.Max(1,(int)(remaining*1000));
                int count=stream.Read(bytes,offset,length-offset);if(count<=0)throw new IOException();offset+=count;
            }
            return bytes;
        }
    }
}
