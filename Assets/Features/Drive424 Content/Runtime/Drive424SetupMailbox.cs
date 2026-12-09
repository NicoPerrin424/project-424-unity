using System;
using System.IO;
using UnityEngine;
namespace Perrinn.Drive424
{
    // One bounded save request for the already paired browser. No credentials or remote URLs enter Unity.
    public sealed class Drive424SetupMailbox : MonoBehaviour
    {
        [Serializable] sealed class Context {public int version;public string accountUid,sessionId;public long startedMonotonicMs,expiresMonotonicMs;}
        [Serializable] sealed class Request {public int version=1;public string accountUid,sessionId,id,colourId;public Drive424UserSetupData carSetup;}
        [Serializable] sealed class Result {public string id,state,error;}
        Context context;string directory,id;float nextRead,requestedAt;int saves;
        string lastDefaults; int defaultUpdates;
        public bool Pending=>id!=null;
        public string Status {get;private set;}
        public static void Attach(GameObject car,string path,string hash,string owner) {
            if(string.IsNullOrEmpty(path))return;
            if(!File.Exists(path)||new FileInfo(path).Length>1024)throw new InvalidDataException("Setup connection unavailable.");
            string json=File.ReadAllText(path);
            if(Drive424Competition.Hash(json)!=hash)throw new InvalidDataException("Setup connection verification failed.");
            var value=JsonUtility.FromJson<Context>(json);
            if(value==null||value.version!=1||value.accountUid!=owner||string.IsNullOrEmpty(value.sessionId)
                ||value.startedMonotonicMs<=0||value.startedMonotonicMs>(long)(Drive424PairClient.Now*1000)+1000
                ||value.expiresMonotonicMs-value.startedMonotonicMs!=28800000
                ||value.expiresMonotonicMs<=(long)(Drive424PairClient.Now*1000))throw new InvalidDataException("Setup connection expired.");
            var bridge=car.AddComponent<Drive424SetupMailbox>();bridge.context=value;bridge.directory=Path.GetDirectoryName(path);
        }
        public void ClearStatus(){if(!Pending)Status=null;}
        public void Save(Drive424UserSetupData data,string colour) {
            if(Pending)return;
            if(context==null||context.expiresMonotonicMs<=(long)(Drive424PairClient.Now*1000)){Status="Reconnect Drive 424 before saving.";return;}
            if(saves>=32){Status="Reconnect Drive 424 before saving again.";return;}
            try {
                data.Validate();if(Array.IndexOf(Drive424AppearanceData.ColourIds,colour)<0)throw new InvalidDataException("Unsupported car colour.");
                string requestId=Guid.NewGuid().ToString("N");
                string raw=JsonUtility.ToJson(new Request {accountUid=context.accountUid,sessionId=context.sessionId,id=requestId,colourId=colour,carSetup=data});
                if(raw.Length>4096)throw new InvalidDataException("Setup request exceeds its limit.");
                string temporary=Path.Combine(directory,"request.tmp"),target=Path.Combine(directory,"request.json");
                File.WriteAllText(temporary,raw);if(File.Exists(target))File.Replace(temporary,target,null);else File.Move(temporary,target);
                id=requestId;saves++;requestedAt=Time.unscaledTime;Status="Saving…";
            } catch(Exception){Status="Couldn’t request a setup save. Try again.";}
        }
        void Update() {
            ReadDefaults();
            if(!Pending||Time.unscaledTime<nextRead)return;nextRead=Time.unscaledTime+1;
            if(context.expiresMonotonicMs<=(long)(Drive424PairClient.Now*1000)){id=null;Status="Save not confirmed. Reconnect Drive 424.";return;}
            if(Time.unscaledTime-requestedAt>10)Status="Waiting for Drive 424 browser connection.";
            try {
                string file=Path.Combine(directory,"result.json");if(!File.Exists(file)||new FileInfo(file).Length>1024)return;
                var result=JsonUtility.FromJson<Result>(File.ReadAllText(file));
                if(result==null||result.id!=id)return;
                if(result.state!="saved"&&result.state!="failed")return;
                id=null;Status=result.state=="saved"?"Setup saved":string.IsNullOrEmpty(result.error)?"Couldn’t save setup. Try again.":result.error;
            } catch(IOException){}catch(ArgumentException){}
        }
        float nextDefaultRead;
        void ReadDefaults() {
            if(context==null || defaultUpdates>=64 || Time.unscaledTime<nextDefaultRead || context.expiresMonotonicMs<=(long)(Drive424PairClient.Now*1000))return;
            nextDefaultRead=Time.unscaledTime+1;
            try {
                string file=Path.Combine(directory,"defaults.json");
                if(!File.Exists(file) || new FileInfo(file).Length>8192)return;
                string raw=File.ReadAllText(file);if(raw==lastDefaults)return;
                lastDefaults=raw;defaultUpdates++;
                var defaults=GetComponent<Drive424DefaultSetup>();if(!defaults)return;
                defaults.UpdateDefaults(JsonUtility.FromJson<Drive424DefaultSetupData>(raw));
            } catch(Exception error) when(error is IOException || error is ArgumentException || error is InvalidOperationException) {
                Status="PERRINN defaults unavailable.";
            }
        }
    }
}
