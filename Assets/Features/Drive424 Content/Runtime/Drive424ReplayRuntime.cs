using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using Perrinn424.UI;
using Perrinn424.Utilities;
namespace Perrinn.Drive424
{
    public sealed class Drive424ReplayRuntime : MonoBehaviour
    {
        public const int RetentionDays=90;
        [Serializable] sealed class HourRequest {public long hour;}
        [Serializable] sealed class DayRequest {public long day;}
        [Serializable] sealed class PartRequest {public long startedAt;public string id;}
        static Drive424ReplayRuntime active;
        Perrinn424CarController source;
        Drive424RecordingAccess access;
        Drive424ReplayView view;
        Drive424ReplayActors actors;
        Drive424RecordingIndex index;
        Drive424RecordingData data;
        Drive424RecordingPart part;
        readonly Dictionary<long,Drive424RecordingDay> overviews=new Dictionary<long,Drive424RecordingDay>();
        readonly Dictionary<long,Drive424RecordingIndex> hours=new Dictionary<long,Drive424RecordingIndex>();
        readonly Dictionary<string,Drive424RecordingData> cache=new Dictionary<string,Drive424RecordingData>();
        readonly HashSet<string> prefetchTried=new HashSet<string>();
        readonly Queue<string> cacheOrder=new Queue<string>();
#if UNITY_EDITOR
        // Deterministic transport for isolated replay loading tests; absent from players.
        internal Func<string,string,int,Action<byte[]>,IEnumerator> recordingDownloadForTests;
#endif
        UnityWebRequest request;
        Coroutine loading,prefetch,indexing;
        double indexDeadline;
        readonly HashSet<long> unavailableHours=new HashSet<long>();
        double at;
        long hour;
        int cursor,generation;
        bool playing,closed,seeking;
        float oldTime;
        float playbackScale=1,resumeScale=1;
        TimeScaleController timeController;
        double lastSeek;
        long? pendingSeek;
        public static void Open(Perrinn424CarController source,Transform parent)
        {
            if(active || !source)return;
            var root=new GameObject("Recorded session playback");
            var runtime=root.AddComponent<Drive424ReplayRuntime>();runtime.oldTime=Time.timeScale;active=runtime;
            try {runtime.Begin(source,parent);}
            catch(Exception error){runtime.Close();Debug.LogWarning("Replay unavailable: "+error.Message);}
        }
        void Begin(Perrinn424CarController car,Transform parent)
        {
            source=car;access=Drive424RecordingAccess.Current;
            if(access==null || !access.Valid)throw new InvalidOperationException("Start a new drive to enable replay.");
            string scene=access.trackId=="spa-francorchamps"?"424 Spa Scene":access.trackId=="silverstone"?"424 Silverstone Scene":access.trackId=="le-mans"?"424 Le Mans Scene":"424 Nordschleife Scene";
            if(source.gameObject.scene.name!=scene)throw new InvalidOperationException("Choose a recording on the current circuit.");
            var live=source.GetComponent<Drive424LiveRuntime>();
            if(live?.Connection?.Running==true && !live.LeaveSession())throw new InvalidOperationException("Leave the live session before replaying.");
            if(source.GetComponent<Drive424PairRuntime>()?.Running==true)throw new InvalidOperationException("End paired driving before replaying.");
            timeController=FindObjectOfType<TimeScaleController>();
            if(timeController){SetPlaybackScale(timeController.TimeScale);timeController.onTimeScaleChanged+=SetPlaybackScale;}
            Time.timeScale=0;
            actors=new Drive424ReplayActors(source,access.accountUid,access.TakeAvatarRead);
            view=new Drive424ReplayView(parent,Toggle,Seek,SelectHour,Close);
            at=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-120000;
            hour=(long)at/86400000*86400000;
            loading=StartCoroutine(LoadHour(hour,(long)at));
        }
        void SetPlaybackScale(float value)
        {
            playbackScale=value;
            if(value>0)resumeScale=value;
            if(playing && value>0)actors?.Rebase(at);
            ApplyPlaybackScale();
        }
        void ApplyPlaybackScale()=>Time.timeScale=playing && loading==null && !seeking && !pendingSeek.HasValue?playbackScale:0;
        void Toggle()
        {
            if(loading!=null)return;
            if(data==null){
                var next=index?.parts.FirstOrDefault(item=>item.startedAt>at);
                loading=StartCoroutine(LoadAt(next?.startedAt??(long)at,true,true));return;
            }
            if(!playing && actors.Count==0 && cursor<data.Motion.Frames.Length){loading=StartCoroutine(LoadAt(data.Motion.Frames[cursor].at,true));return;}
            playing=!playing || playbackScale<=0;
            if(playing){if(playbackScale<=0)playbackScale=resumeScale;actors.Rebase(at);}
            ApplyPlaybackScale();
        }
        void Seek(long target)
        {
            if(index==null)return;
            pendingSeek=Math.Max(hour,Math.Min(hour+86399999,target));Time.timeScale=0;
            if(Drive424PairClient.Now-lastSeek<.5)return;
            ApplySeek();
        }
        void ApplySeek()
        {
            if(!pendingSeek.HasValue)return;
            long target=pendingSeek.Value;pendingSeek=null;at=target;lastSeek=Drive424PairClient.Now;
            CancelLoad();loading=StartCoroutine(LoadAt(target,playing));
        }
        void SelectHour(long value)
        {
            CancelLoad();playing=false;index=null;data=null;actors.Reset();hour=value;
            loading=StartCoroutine(LoadHour(value,value));
        }
        void CancelLoad()
        {
            generation++;request?.Abort();request?.Dispose();request=null;
            if(loading!=null)StopCoroutine(loading);loading=null;
            if(prefetch!=null)StopCoroutine(prefetch);prefetch=null;
            if(indexing!=null)StopCoroutine(indexing);indexing=null;
            Time.timeScale=0;
        }
        IEnumerator LoadHour(long selected,long target,bool resume=false)
        {
            Time.timeScale=0;view.Status("Loading recording…");
            hour=selected;indexDeadline=Drive424PairClient.Now+45;unavailableHours.Clear();
            long currentHour=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/3600000*3600000;
            hours.Remove(currentHour); // Explicit date selection refreshes the still-growing hour once.
            index=new Drive424RecordingIndex {parts=Array.Empty<Drive424RecordingPart>()};
            view.SetHour(hour,index);MergeHours(); // Show the full-day axis immediately, reusing cached metadata.
            if(selected==currentHour/86400000*86400000)overviews.Remove(selected);
            if(!overviews.ContainsKey(selected) && access.TakeIndexRead()) {
                byte[] bytes=null;
                yield return Download(access.indexUrl,JsonUtility.ToJson(new DayRequest {day=selected}),16*1024,value=>bytes=value,false);
                Drive424RecordingDay overview=null;
                if(bytes!=null)try {overview=JsonUtility.FromJson<Drive424RecordingDay>(Encoding.UTF8.GetString(bytes));}catch{}
                if(overview!=null && overview.Valid(access.trackId,selected)) {
                    if(overviews.Count>=8)overviews.Remove(overviews.Keys.First());
                    overviews[selected]=overview;MergeHours();
                }
            }
            yield return LoadAt(target,resume);
        }
        void MergeHours()
        {
            index=new Drive424RecordingIndex {parts=hours.Where(pair=>pair.Key>=hour && pair.Key<hour+86400000)
                .SelectMany(pair=>pair.Value.parts).OrderBy(item=>item.startedAt).ToArray(),
                overview=overviews.TryGetValue(hour,out var overview)?overview:null,
                detailedHours=hours.Keys.Where(at=>at>=hour && at<hour+86400000).ToArray()};
            view.UpdateIndex(index);
        }
        IEnumerator ReadHour(long selectedHour,bool foreground)
        {
            if(hours.ContainsKey(selectedHour) || unavailableHours.Contains(selectedHour))yield break;
            if(selectedHour>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) {
                hours[selectedHour]=new Drive424RecordingIndex {parts=Array.Empty<Drive424RecordingPart>()};MergeHours();yield break;
            }
            if(!access.TakeIndexRead()){unavailableHours.Add(selectedHour);view.IndexUnavailable();yield break;}
            byte[] bytes=null;
            yield return Download(access.indexUrl,JsonUtility.ToJson(new HourRequest {hour=selectedHour}),512*1024,value=>bytes=value,false);
            Drive424RecordingIndex slice=null;
            if(bytes!=null)try {
                slice=JsonUtility.FromJson<Drive424RecordingIndex>(Encoding.UTF8.GetString(bytes));
                if(slice==null || !slice.Valid(access.trackId,selectedHour))slice=null;
            }catch {slice=null;}
            if(slice==null){unavailableHours.Add(selectedHour);view.IndexUnavailable();if(foreground)view.Status("Recording unavailable.");yield break;}
            hours[selectedHour]=slice;MergeHours();
        }
        void StartMetadata()
        {
            if(indexing==null && Drive424PairClient.Now<indexDeadline)indexing=StartCoroutine(FillDay());
        }
        IEnumerator FillDay()
        {
            yield return null;
            long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            for(int offset=0;offset<24;offset++) {
                long selectedHour=hour+offset*3600000L;
                if(selectedHour>now || selectedHour+3600000<=now-RetentionDays*86400000L)continue;
                while(loading!=null || prefetch!=null || pendingSeek.HasValue)yield return null;
                if(Drive424PairClient.Now>=indexDeadline){view.IndexUnavailable();break;}
                yield return ReadHour(selectedHour,false);
                yield return null; // Give foreground playback/prefetch the serial HTTP lane first.
            }
            indexing=null;
        }
        IEnumerator LoadAt(long requestedAt,bool resume,bool fromPlayback=false)
        {
            double target=fromPlayback?Math.Max(at,requestedAt):requestedAt;
            Time.timeScale=0; // Pause before yielding so physics cannot outrun a loading playhead.
            yield return null; // Let the owner retain the coroutine before a cached seek can complete.
            Time.timeScale=0;at=target;seeking=true;data=null;part=null;
            while(prefetch!=null)yield return null;
            if(index==null || target<hour || target>=hour+86400000){loading=null;seeking=false;yield break;}
            long selectedHour=(long)target/3600000*3600000;
            if(!hours.ContainsKey(selectedHour)) {
                view.Status("Loading recording…");yield return ReadHour(selectedHour,true);
                if(!hours.ContainsKey(selectedHour)){view.Status("Recording unavailable.");playing=false;loading=null;seeking=false;StartMetadata();yield break;}
            }
            part=index.parts.LastOrDefault(item=>item.startedAt<=target && item.endedAt>=target);
            if(part==null){actors.Reset();view.Status("");playing=false;loading=null;seeking=false;StartMetadata();yield break;}
            target=Math.Max(part.startedAt,Math.Min(part.endedAt,target));at=target;
            if(!cache.TryGetValue(part.id,out data)) {
                if(!access.TakeChunkRead()){view.Status("Replay download limit reached. Start a new drive.");loading=null;seeking=false;yield break;}
                view.Status("Loading recording…");byte[] bytes=null;
                yield return Download(access.chunkUrl,JsonUtility.ToJson(new PartRequest {startedAt=part.startedAt,id=part.id}),2*1024*1024,value=>bytes=value);
                if(bytes==null){playing=false;loading=null;seeking=false;yield break;}
                try {
                    using(var hash=System.Security.Cryptography.SHA256.Create()) {
                        string digest=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                        if(digest!=part.sha256 || bytes.Length!=part.bytes)throw new InvalidOperationException();
                    }
                    data=Drive424RecordingData.Decode(bytes,access.trackId);
                    if(data.Header.id!=part.id || data.Header.startedAt!=part.startedAt)throw new InvalidOperationException();
                    cache.Add(part.id,data);cacheOrder.Enqueue(part.id);
                    while(cacheOrder.Count>2)cache.Remove(cacheOrder.Dequeue());
                } catch {view.Status("Recording could not be verified.");playing=false;loading=null;seeking=false;yield break;}
            }
            if(fromPlayback)target=Math.Max(target,data.Motion.Frames.Length>0?data.Motion.Frames[0].at:target);at=target;
            if(!fromPlayback)actors.Reset();
            // One bounded pass over at most 12,000 samples. Only the latest two per seat warm the shared predictor.
            var latest=new Dictionary<int,List<int>>();cursor=0;
            while(cursor<data.Motion.Frames.Length && data.Motion.Frames[cursor].at<=target) {
                int frameIndex=cursor++;var frame=data.Motion.Frames[frameIndex];int slot=data.Header.drivers[frame.car].slot;
                if(!latest.TryGetValue(slot,out var frames))latest[slot]=frames=new List<int>(2);
                frames.Add(frameIndex);if(frames.Count>2)frames.RemoveAt(0);
            }
            foreach(int frameIndex in latest.Values.SelectMany(value=>value).OrderBy(value=>value)) {
                var frame=data.Motion.Frames[frameIndex];
                if(target-frame.at<=250)actors.Feed(frame,data.Header.drivers[frame.car],target,data.Motion.Next(frameIndex),true);
            }
            actors.Rebase(target);actors.Tick(target,true);view.Status("");
            playing=resume;loading=null;seeking=false;ApplyPlaybackScale();StartMetadata();
        }
        IEnumerator Prefetch(Drive424RecordingPart upcoming)
        {
            yield return null;
            if(!access.TakeChunkRead()){prefetch=null;yield break;}
            byte[] bytes=null;
            yield return Download(access.chunkUrl,JsonUtility.ToJson(new PartRequest {startedAt=upcoming.startedAt,id=upcoming.id}),2*1024*1024,value=>bytes=value);
            if(bytes!=null)try {
                using(var hash=System.Security.Cryptography.SHA256.Create()) {
                    string digest=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                    if(digest!=upcoming.sha256 || bytes.Length!=upcoming.bytes)throw new InvalidOperationException();
                }
                var next=Drive424RecordingData.Decode(bytes,access.trackId);
                if(next.Header.id!=upcoming.id || next.Header.startedAt!=upcoming.startedAt)throw new InvalidOperationException();
                cache[upcoming.id]=next;cacheOrder.Enqueue(upcoming.id);
                while(cacheOrder.Count>2)cache.Remove(cacheOrder.Dequeue());
            }catch{view.Status("Next recording segment unavailable.");}
            prefetch=null;
        }
        IEnumerator Download(string url,string body,int maximum,Action<byte[]> complete,bool report=true)
        {
#if UNITY_EDITOR
            if(recordingDownloadForTests!=null){yield return recordingDownloadForTests(url,body,maximum,complete);yield break;}
#endif
            int context=generation;
            while(request!=null){if(closed || context!=generation)yield break;yield return null;}
            if(closed || context!=generation)yield break;
            using(var download=new UnityWebRequest(url,"POST")) {
                request=download;download.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));download.downloadHandler=new DownloadHandlerBuffer();
                download.SetRequestHeader("Content-Type","application/json");download.SetRequestHeader("Authorization","Replay "+access.token);
                download.timeout=15;download.redirectLimit=0;
                var operation=download.SendWebRequest();
                while(!operation.isDone) {
                    if(closed || context!=generation || download.downloadedBytes>(ulong)maximum){download.Abort();break;}
                    yield return null;
                }
                if(context!=generation || closed)yield break;
                request=null;
                if(download.result!=UnityWebRequest.Result.Success || download.downloadedBytes>(ulong)maximum) {
                    if(report)view.Status(download.responseCode==403?"Replay permission expired. Start a new drive.":"Recording unavailable. Select a time to retry.");yield break;
                }
                complete(download.downloadHandler.data);
            }
        }
        void FeedFrames(ref int work)
        {
            var motion=data.Motion;
            while(cursor<motion.Frames.Length && motion.Frames[cursor].at<=at && work<200) {
                int frameIndex=cursor++;var frame=motion.Frames[frameIndex];work++;
                actors.Feed(frame,data.Header.drivers[frame.car],at,motion.Next(frameIndex),true);
            }
        }
        void Update()
        {
            if(closed)return;
            if(!source || access==null || !access.Valid || source.GetComponent<Drive424LiveRuntime>()?.Connection?.Running==true){Close();return;}
            actors.RefreshFrameRate();
            if(pendingSeek.HasValue && Drive424PairClient.Now-lastSeek>=.5)ApplySeek();
            if(playing && loading==null && !seeking && !pendingSeek.HasValue && data!=null) {
                at+=Time.deltaTime*1000; // Same bounded simulation clock as the clone physics.
                int work=0;
                FeedFrames(ref work);
                if(at>part.endedAt) {
                    var next=index.parts.FirstOrDefault(item=>item.startedAt>part.startedAt);
                    if(next!=null) {
                        if(next.startedAt<=at && cache.TryGetValue(next.id,out var following)) {
                            // A verified cached minute continues in this frame, preserving the playhead and clones.
                            data=following;part=next;cursor=0;
                            at=Math.Max(at,data.Motion.Frames[0].at);
                            FeedFrames(ref work);
                        } else loading=StartCoroutine(LoadAt(next.startedAt,true,true));
                    }
                    else {playing=false;Time.timeScale=0;view.Status("");}
                }
            }
            if(playing && loading==null && prefetch==null && request==null && part!=null && part.endedAt-at<5000) {
                var next=index.parts.FirstOrDefault(item=>item.startedAt>part.startedAt);
                if(next!=null && !cache.ContainsKey(next.id) && prefetchTried.Add(next.id))prefetch=StartCoroutine(Prefetch(next));
            }
            if(loading==null && !seeking && !pendingSeek.HasValue)actors.Tick(at,!playing || Time.timeScale<=0);
            view.Tick(pendingSeek??(long)at,playing && playbackScale>0,actors.SelectedName,actors.Count);
        }
#if UNITY_EDITOR
        public static void CloseEditorPlayback(Drive424RecordingAccess access)
        {
            if (active && ReferenceEquals(active.access, access)) active.Close();
        }
        public static void CloseEditorPlayback()
        {
            if (active) active.Close();
        }
#endif
        public void Close()
        {
            if(closed)return;
            closed=true;
            if(timeController)timeController.onTimeScaleChanged-=SetPlaybackScale;
            CancelLoad();
            view?.Dispose();view=null;
            actors?.Dispose();actors=null;
            Time.timeScale=oldTime;Perrinn424.Utilities.TimeScaleController.EnforceRealTime();
            if(active==this)active=null;Destroy(gameObject);
        }
        void OnDisable(){Close();}
    }
}
