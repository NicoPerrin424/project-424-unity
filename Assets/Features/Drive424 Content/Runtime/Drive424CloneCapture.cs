#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
namespace Perrinn.Drive424
{
    // Local value-only capture: <=4802 interval rows, <=256 setting events, <=9 peers/row.
    // No network, identities or controls. File IO runs once on a background worker.
    public sealed class Drive424CloneCapture:MonoBehaviour
    {
        [Serializable] public sealed class Peer
        {
            public int slot,level,updates,recoveries;
            public float trackingError,receivedAgeMs;
            public bool physics,contact;
        }
        [Serializable] public sealed class Row
        {
            public string kind,settings,constraints,detailSettings;
            public bool testGap,renderClone;
            public float testGapSeconds;public int testSlot;
            public double time,simulationTime,frameMs,maxFrameMs;
            public int frames;
            public double predictionMs,roadMs,constraintMs,transportMs,detailMs;
            public long predictionCalls,constraintCalls;
            public Peer[] peers;
        }
        public const int MaximumSeconds=1200;
        const int MaximumSamples=MaximumSeconds*4;
        const int MaximumRows=MaximumSamples+256+2;
        readonly Row[] rows=new Row[MaximumRows];
        int count,events,intervals,frames;
        double start,next,frameSum,maximumFrame;
        Drive424LiveRuntime session;
        Task<string> saving;
        public bool Saving => saving!=null && !saving.IsCompleted;
        public bool Recording {get;private set;}
        public string Status {get;private set;}
        public string SavedPath {get;private set;}
        public string StopReason {get;private set;}
        public void Begin(Drive424LiveRuntime runtime)
        {
            if(Recording || saving!=null && !saving.IsCompleted)return;
            Array.Clear(rows,0,rows.Length);session=runtime;count=events=intervals=frames=0;frameSum=maximumFrame=0;
            start=Drive424PairClient.Now;next=start+.25;Recording=true;SavedPath=null;StopReason=null;Status="Recording local A/B capture.";
            MarkSettings();
        }
        public void MarkSettings()
        {
            if(!Recording)return;
            if(events>=256 || count>=MaximumRows){StopCapture("Settings limit reached");return;}
            events++;Add("settings");
        }
        void LateUpdate()
        {
            if(saving?.IsCompleted==true){
                try{SavedPath=saving.GetAwaiter().GetResult();Status=SavedPath;}catch(Exception e){Status="Capture save failed: "+e.Message;}
                saving=null;
            }
            if(!Recording)return;
            double now=Drive424PairClient.Now;
            frames++;double ms=Time.unscaledDeltaTime*1000;frameSum+=ms;maximumFrame=Math.Max(maximumFrame,ms);
            if(now-start>=MaximumSeconds){StopCapture("Twenty-minute limit reached");return;}
            if(session==null || !session.Running){StopCapture("Session ended");return;}
            if(now>=next){
                if(intervals>=MaximumSamples){StopCapture("Sample limit reached");return;}
                intervals++;Add("sample");next=now+.25;frames=0;frameSum=maximumFrame=0;
            }
        }
        void Add(string kind)
        {
            if(count>=MaximumRows)return;
            var row=new Row {kind=kind,time=Drive424PairClient.Now-start,simulationTime=Time.fixedTimeAsDouble,
                settings="100 Hz / 100 ms / synchronous wheels",constraints="full XYZ/quaternion pose; relative suspension motion",
                detailSettings=JsonUtility.ToJson(session.DetailSettings),testGap=session.EditorUseTestGap,
                testGapSeconds=session.EditorTestGap,testSlot=session.EditorTestSlot,renderClone=session.EditorCloneRenderingEnabled,
                frames=frames,frameMs=frames>0?frameSum/frames:0,maxFrameMs=maximumFrame,
                predictionMs=Drive424CloneProfile.Prediction.Milliseconds,roadMs=Drive424CloneProfile.Road.Milliseconds,
                constraintMs=Drive424CloneProfile.Constraint.Milliseconds,transportMs=Drive424CloneProfile.Transport.Milliseconds,
                detailMs=Drive424CloneProfile.Detail.Milliseconds,
                predictionCalls=Drive424CloneProfile.Prediction.Calls,constraintCalls=Drive424CloneProfile.Constraint.Calls};
            var peers=new System.Collections.Generic.List<Peer>(4);
            for(int slot=0;slot<Drive424LiveConnection.Capacity;slot++){
                var input=session.EditorCloneInput(slot);if(!input)continue;
                var detail=session.EditorDetail(slot);
                peers.Add(new Peer {slot=slot,level=(int)detail.Level,physics=input.PhysicsActive,
                    contact=input.Collisions?.IsColliding??false,updates=input.PositionUpdates,
                    recoveries=input.PhysicsRecoveryCount,
                    trackingError=float.IsInfinity(input.PredictionError)||float.IsNaN(input.PredictionError)?-1:input.PredictionError,
                    receivedAgeMs=(float)((Drive424PairClient.Now-input.Client.ReceivedAt)*1000)});
            }
            row.peers=peers.ToArray();rows[count++]=row;
        }
        public void StopCapture(string reason=null)
        {
            if(!Recording)return;
            StopReason=reason??"Stopped";
            Add("end");Recording=false;
            var copy=new Row[count];Array.Copy(rows,copy,count);
            string directory=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/Drive424PairDiagnostics"));
            float step=Time.fixedDeltaTime;string unity=Application.unityVersion;
            saving=Task.Run(()=>Write(directory,copy,step,unity));Status="Saving A/B capture.";
        }
        static string Write(string directory,Row[] records,float step,string unity)
        {
            Directory.CreateDirectory(directory);
            string path=Path.Combine(directory,"clone-ab-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".jsonl");
            using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read))
            using(var writer=new StreamWriter(stream,new UTF8Encoding(false))) {
                long bytes=0;
                WriteBounded(writer,ref bytes,"{\"kind\":\"metadata\",\"schemaVersion\":2,\"unity\":\""+unity+"\",\"fixedStep\":"+step.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+",\"timings\":\"cumulative inclusive main-thread CPU ms; use deltas; road is inside prediction; transport and prediction are inside constraint; prediction is inside detail; excludes native simulation and GPU\"}");
                foreach(var record in records)WriteBounded(writer,ref bytes,JsonUtility.ToJson(record));
            }
            return path;
        }
        static void WriteBounded(StreamWriter writer,ref long bytes,string line)
        {
            long next=bytes+Encoding.UTF8.GetByteCount(line)+Encoding.UTF8.GetByteCount(writer.NewLine);
            if(next>16*1024*1024)throw new IOException("Capture exceeds 16 MiB.");
            writer.WriteLine(line);bytes=next;
        }
        void OnDisable()
        {
            StopCapture("Context ended");
            // One bounded drain on context exit; a running value-only save may finish independently.
            try{saving?.Wait(2000);}catch(Exception e){Debug.LogWarning("A/B capture save failed: "+e.Message);}
        }
    }
}
#endif
