using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace Perrinn.Drive424
{
    public sealed class Drive424ReplayActors : IDisposable
    {
        sealed class Actor : IDisposable
        {
            public Drive424RecordedDriver Driver;public Drive424PairClient Peer;
            public Drive424PairClone Clone;public bool SourceAligned;public bool PresentationReady;public long At;public Drive424PairProtocol.State Latest;
            public void Dispose(){Clone?.Dispose();Peer?.Dispose();}
        }
        readonly Perrinn424CarController source;
        readonly string owner;
        readonly Func<bool> avatarBudget;
        readonly Dictionary<int,Actor> actors=new Dictionary<int,Actor>();
        readonly Drive424TrafficDisplay traffic;
        readonly Drive424CloneCameraView camera;
        readonly Drive424ReplaySourceHold hold;
        readonly Drive424ReplayCockpit cockpit;
        readonly Drive424ReplayTelemetry telemetry;
        readonly Drive424ClonePhysicsBudget physicsBudget=new Drive424ClonePhysicsBudget(10);
        readonly float[] physicsDistances=new float[10];
        double nextPhysicsSelection;
        int lastPresented=-1;
        int selected=-1;long at;string preferred;
        bool disposed;
        public string[] Names=>actors.OrderBy(pair=>pair.Key).Select(pair=>pair.Value.Driver.Presentation.displayName).ToArray();
        public int Count=>actors.Values.Count(actor=>actor.Clone!=null && at-actor.At<=250);
        public GameObject SelectedCar=>actors.TryGetValue(selected,out var actor)?actor.Clone?.Root:null;
        public string SelectedName=>actors.TryGetValue(selected,out var actor)?actor.Driver.Presentation.displayName:"—";
        public Drive424ReplayActors(Perrinn424CarController source,string owner,Func<bool> avatarBudget=null)
        {
            this.source=source;this.owner=owner;this.avatarBudget=avatarBudget;
            camera=Drive424CloneCameraView.Create(source.transform);
            traffic=Drive424TrafficDisplay.Ensure(source.transform);
            traffic.SetReplaySelection(Select);
            hold=new Drive424ReplaySourceHold(source);
            cockpit=new Drive424ReplayCockpit(source);
            telemetry=new Drive424ReplayTelemetry(source);
        }
        public void RefreshFrameRate()=>cockpit.RefreshFrameRate();
        public void Feed(Drive424RecordingData.Frame frame,Drive424RecordedDriver driver,double time,Drive424RecordingData.Frame? next=null,bool sourceAligned=false)
        {
            at=(long)time;
            if(actors.TryGetValue(driver.slot,out var actor) && actor.Driver.id!=driver.id){Remove(driver.slot);actor=null;}
            if(actor==null) {
                if(actors.Count>=10)return;
                actor=new Actor {Driver=driver,Peer=Drive424PairClient.CreateRecordingPeer()};
                actors.Add(driver.slot,actor);
            }
            double age=Math.Max(0,(time-frame.at)/1000d)+(sourceAligned?0:frame.state.poseAge);
            if(age>.25)return;
            uint epoch=actor.Peer.ReferenceEpoch;
            if(!actor.Peer.AcceptRecording(frame.state,Drive424PairClient.Now,age))return;
            actor.At=frame.at;actor.Latest=frame.state;actor.SourceAligned=sourceAligned;
            if(next.HasValue && next.Value.car==frame.car)actor.Peer.ClonePrediction.OfferFuture(next.Value.state,actor.Peer.ReferenceEpoch);
            if(actor.Clone!=null && actor.Peer.ReferenceEpoch!=epoch){
                if(selected==driver.slot){camera.ReleaseVehicle();cockpit.Follow(null);telemetry.Follow(null);}
                actor.Clone.Dispose();actor.Clone=null;
            }
            if(actor.Clone==null) {
                actor.Clone=hold.Create(actor.Peer);
                Drive424CarPaint.ApplyRemote(actor.Clone.Root,driver.Presentation);
                actor.Clone.Detail.RefreshRendering();
                actor.Clone.Input.PhysicsStateChanged+=()=>IgnoreContacts(actor);
                IgnoreContacts(actor);
            }
            if(selected<0 || preferred==null && driver.accountUid==owner || driver.id==preferred)selected=driver.slot;
        }
        void IgnoreContacts(Actor actor)
        {
            if(actor.Clone?.Root==null)return;
            foreach(var other in actors.Values) {
                if(other==actor || other.Clone?.Root==null)continue;
                foreach(var a in actor.Clone.Root.GetComponentsInChildren<Collider>(true))
                    foreach(var b in other.Clone.Root.GetComponentsInChildren<Collider>(true))
                        if(a.enabled && b.enabled)Physics.IgnoreCollision(a,b,true);
            }
        }
        public void Rebase(double time)
        {
            at=(long)time;
            foreach(var actor in actors.Values) {
                if(actor.Clone==null)continue;
                double age=(actor.SourceAligned?0:actor.Latest.poseAge)+Math.Max(0,time-actor.At)/1000d;
                if(age<=.25)actor.Peer.RebaseRecording(Drive424PairClient.Now,age);
            }
        }
        void Select(string key)
        {
            if(!key.StartsWith("recorded-") || !int.TryParse(key.Substring(9),out int slot) || !actors.TryGetValue(slot,out var actor) || actor.Clone==null)return;
            selected=slot;preferred=actor.Driver.id;nextPhysicsSelection=0;
        }
        public void SelectNext()
        {
            var slots=actors.Where(pair=>pair.Value.Clone!=null).Select(pair=>pair.Key).OrderBy(value=>value).ToArray();
            if(slots.Length==0)return;
            selected=slots[(Array.IndexOf(slots,selected)+1)%slots.Length];nextPhysicsSelection=0;preferred=actors[selected].Driver.id;
        }
        public void Tick(double time,bool paused)
        {
            // Wall-time packet silence is irrelevant to loaded playback. Renew only while
            // the last recorded pose remains within the existing 250 ms replay-time bound.
            Rebase(time);
            foreach(var slot in actors.Where(pair=>time-pair.Value.At>5000).Select(pair=>pair.Key).ToArray())Remove(slot);
            if(!actors.TryGetValue(selected,out var followed) || followed.Clone==null) {
                selected=actors.FirstOrDefault(pair=>pair.Value.Clone!=null).Key;
                actors.TryGetValue(selected,out followed);
            }
            // Keep the car identity, not its temporary roster position or seat number.
            // An absent preferred car may use a fallback without replacing that preference.
            if(preferred==null && followed?.Clone!=null)preferred=followed.Driver.id;
            if(followed!=null && lastPresented!=selected){followed.PresentationReady=false;lastPresented=selected;}
            var observer=followed?.Clone?.Root?followed.Clone.Root.transform:null;
            if(observer) {
                camera.FollowVehicle(observer);
                cockpit.Follow(followed.Clone.Car);cockpit.Tick(followed.Latest);telemetry.Follow(followed.Clone.Car);
                traffic.SetReplayObserver(observer,followed.Driver.Presentation.displayName,()=>at/1000d,avatarBudget);
            }
            double now=Drive424PairClient.Now;
            if(now>=nextPhysicsSelection) {
                nextPhysicsSelection=now+.2;
                for(int slot=0;slot<10;slot++)physicsDistances[slot]=float.NaN;
                foreach(var pair in actors)if(pair.Key!=selected && pair.Value.Clone!=null)
                    physicsDistances[pair.Key]=pair.Value.Clone.Detail.PhysicsCandidateDistance(observer?observer.position:source.transform.position,now);
                physicsBudget.Select(physicsDistances);
                foreach(var pair in actors)pair.Value.Clone?.Detail.SetPhysicsAllowed(pair.Key==selected || physicsBudget.Allows(pair.Key));
            }
            foreach(var pair in actors) {
                var actor=pair.Value;
                if(actor.Clone==null)continue;
                string key="recorded-"+pair.Key;
                if(pair.Key==selected){traffic.Remove(key);registered.Remove(key);}
                else if(!registered.Contains(key)) {
                    traffic.Register(key,actor.Clone.Root.transform,actor.Driver.Presentation,()=>actor.Clone!=null && at-actor.At<=250);
                    registered.Add(key);
                }
                actor.Clone.Detail.CameraObserved=pair.Key==selected;
                if(!paused || !actor.PresentationReady){actor.Clone.Detail.Step(observer?observer.position:source.transform.position,now);actor.PresentationReady=true;}
            }
        }
        readonly HashSet<string> registered=new HashSet<string>();
        void Remove(int slot)
        {
            if(!actors.TryGetValue(slot,out var actor))return;
            if(slot==selected){camera.ReleaseVehicle();cockpit.Follow(null);telemetry.Follow(null);}
            traffic.Remove("recorded-"+slot);registered.Remove("recorded-"+slot);actor.Dispose();actors.Remove(slot);
        }
        public void Reset()
        {
            camera.ReleaseVehicle();cockpit.Follow(null);telemetry.Follow(null);
            foreach(var slot in actors.Keys.ToArray())Remove(slot);
            selected=lastPresented=-1;nextPhysicsSelection=0;
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            // Release the followed car while the camera/cockpit bindings still exist.
            Reset();
            camera.Dispose();cockpit.Dispose();telemetry.Dispose();
            if(traffic){traffic.SetReplaySelection(null);traffic.SetReplayObserver(null,null,null);}
            hold.Dispose();
        }
    }
}
