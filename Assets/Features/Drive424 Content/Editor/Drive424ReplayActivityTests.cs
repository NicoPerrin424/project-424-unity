#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

public class Drive424ReplayActivityTests
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static Type ViewType=>typeof(Perrinn424.UI.UserInterfaceController).Assembly.GetType("Perrinn424.UI.Drive424ReplayView",true);
    static object View(Transform parent)=>(IDisposable)Activator.CreateInstance(ViewType,new object[]{parent,(Action)(()=>{}),(Action<long>)(_=>{}),(Action<long>)(_=>{}),(Action)(()=>{})});
    [TestCase(1920,1080)] [TestCase(960,540)] [TestCase(390,844)]
    public void CompactControlsKeepTimeOnlyHoverAboveTheBarWithoutMovingOrSeeking(int width,int height)
    {
        var root=new GameObject("Compact replay fixture",typeof(RectTransform),typeof(Canvas));
        ((RectTransform)root.transform).sizeDelta=new Vector2(width,height);
        int seeks=0;
        var view=Activator.CreateInstance(ViewType,new object[]{root.transform,(Action)(()=>{}),(Action<long>)(_=>seeks++),(Action<long>)(_=>{}),(Action)(()=>{})});
        try {
            ViewType.GetMethod("SetHour").Invoke(view,new object[]{0L,new Drive424RecordingIndex{parts=Array.Empty<Drive424RecordingPart>()}});
            ViewType.GetMethod("Tick").Invoke(view,new object[]{43200000L,false,"Recorded driver",1});
            var bar=(RectTransform)root.transform.Find("Replay timeline");
            var slider=root.GetComponentInChildren<Slider>();var area=(RectTransform)slider.transform;
            var tooltip=(RectTransform)bar.Find("Inspected time label");
            var timeline=Array.Find(slider.GetComponents<MonoBehaviour>(),item=>item.GetType().Name=="Drive424ReplayTimeline");
            var before=bar.rect;var position=bar.anchoredPosition;
            Assert.That(bar.rect.height,Is.LessThanOrEqualTo(148),"Remove the large empty gap instead of hiding controls");
            Assert.That(area.rect.height,Is.GreaterThanOrEqualTo(44),"Retain a usable full-height timeline hit area");
            var back=(RectTransform)bar.Find("‹ 10s");
            Assert.That(-area.anchoredPosition.y,Is.GreaterThan(-back.anchoredPosition.y+back.rect.height),"The timeline starts below the transport controls");
            foreach(float fraction in new[]{0f,.5f,1f}) {
                var pointer=new UnityEngine.EventSystems.PointerEventData(null){position=RectTransformUtility.WorldToScreenPoint(null,area.TransformPoint(new Vector3(area.rect.width*fraction,-area.rect.height*.5f)))};
                timeline.GetType().GetMethod("OnPointerEnter").Invoke(timeline,new object[]{pointer});
                Assert.That(tooltip.gameObject.activeSelf,Is.True);
                Assert.That(tooltip.GetComponentInChildren<Text>().text,Does.Match(@"^\d{2}:\d{2}:\d{2}$"),"The hover preview needs only the seek time");
                var corners=new Vector3[4];tooltip.GetWorldCorners(corners);
                Assert.That(bar.InverseTransformPoint(corners[0]).y,Is.GreaterThan(bar.rect.yMax),"Preview floats above the whole bar, clear of controls");
                Assert.That(tooltip.anchoredPosition.x,Is.InRange(20,bar.rect.width-20-tooltip.rect.width),"Clamp the preview at both timeline edges");
                Assert.That(bar.rect,Is.EqualTo(before));Assert.That(bar.anchoredPosition,Is.EqualTo(position));
            }
            timeline.GetType().GetMethod("OnCancel").Invoke(timeline,new object[]{null});
            Assert.That(tooltip.gameObject.activeSelf,Is.False);
            Assert.That(seeks,Is.Zero,"Inspection and dismissal never seek or request recordings");
        } finally {Object.DestroyImmediate(root);}
    }
    [Test] public void SparseActivityStaysVisibleAndOrderedWhileEmptyBinsRemainEmpty()
    {
        var root=new GameObject("Sparse activity fixture",typeof(RectTransform),typeof(Canvas));var view=View(root.transform);
        try {
            var graphic=root.GetComponentInChildren<Slider>().transform.Find("Recorded activity").GetComponent<Graphic>();
            Assert.That(graphic.rectTransform.rect.height,Is.GreaterThanOrEqualTo(36),"Reserve enough graph height to read activity variation");
            graphic.GetType().GetMethod("Set").Invoke(graphic,new object[]{new[]{0f,.1f,1f,5f,10f},.2f});
            using(var vertices=new VertexHelper()) {
                graphic.GetType().GetMethod("OnPopulateMesh",Hidden,null,new[]{typeof(VertexHelper)},null).Invoke(graphic,new object[]{vertices});
                var mesh=new Mesh();
                try {
                    vertices.FillMesh(mesh);var points=mesh.vertices;
                    Assert.That(points.Length,Is.EqualTo(16),"The empty bin must not create a bar");
                    float previous=0;
                    for(int i=0;i<points.Length;i+=4) {
                        float height=points[i+1].y-points[i].y;
                        Assert.That(height,Is.GreaterThanOrEqualTo(6),"Even sparse positive activity remains visibly taller than a hairline");
                        Assert.That(height,Is.GreaterThan(previous),"Stronger activity retains a taller peak");
                        Assert.That(height,Is.LessThanOrEqualTo(graphic.rectTransform.rect.height));previous=height;
                    }
                } finally {Object.DestroyImmediate(mesh);}
            }
        } finally {Object.DestroyImmediate(root);}
    }
    [TestCase(true)] [TestCase(false)]
    public void DayOverviewIsRenderedBeforeAnyReplayChunkCompletesAndLegacyServersStillWork(bool available)
    {
        var root=new GameObject("Activity loading fixture",typeof(RectTransform),typeof(Canvas));
        var host=new GameObject("Activity runtime fixture");var runtime=host.AddComponent<Drive424ReplayRuntime>();
        var view=View(root.transform);float speed=Time.timeScale;
        long day=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/86400000*86400000-86400000;
        var order=new List<string>();
        void Set(string name,object value)=>typeof(Drive424ReplayRuntime).GetField(name,Hidden).SetValue(runtime,value);
        IEnumerator Response(string url,string body,int maximum,Action<byte[]> complete)
        {
            if(body.Contains("\"day\"")) {
                order.Add("day");Assert.That(maximum,Is.EqualTo(16*1024));yield return null;
                if(available)complete(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Drive424RecordingDay{
                    version=1,trackId="silverstone",day=day,stepSeconds=600,complete=true,
                    activity=new[]{new Drive424RecordingActivity{second=43200,close=7}},raceStarts=Array.Empty<long>()})));
            } else if(body.Contains("\"hour\"")) {
                order.Add("hour");Assert.That(maximum,Is.EqualTo(512*1024));yield return null;
                complete(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Drive424RecordingIndex{
                    version=1,trackId="silverstone",hour=day+18*3600000,parts=new[]{new Drive424RecordingPart{
                        id=new string('d',32),startedAt=day+18*3600000,endedAt=day+18*3600000+60000}}})));
            } else {order.Add("chunk");Assert.That(maximum,Is.EqualTo(2*1024*1024));while(true)yield return null;}
        }
        try {
            Set("view",view);Set("access",new Drive424RecordingAccess { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),trackId="silverstone",indexUrl="index",chunkUrl="chunk"});
            Set("recordingDownloadForTests",(Func<string,string,int,Action<byte[]>,IEnumerator>)Response);
            var load=(IEnumerator)typeof(Drive424ReplayRuntime).GetMethod("LoadHour",Hidden).Invoke(runtime,new object[]{day,day+18*3600000+1000,false});
            var stack=new Stack<IEnumerator>();stack.Push(load);
            for(int step=0;step<100 && stack.Count>0;step++) {
                var active=stack.Peek();if(!active.MoveNext()){stack.Pop();continue;}
                if(active.Current is IEnumerator nested)stack.Push(nested);
            }
            Assert.That(order,Is.EqualTo(new[]{"day","hour","chunk"}));
            var index=(Drive424RecordingIndex)typeof(Drive424ReplayRuntime).GetField("index",Hidden).GetValue(runtime);
            Assert.That(index.overview!=null,Is.EqualTo(available));
            if(available)Assert.That(index.overview.activity[0].close,Is.EqualTo(7),"The whole-day graph exists while the first chunk is still blocked");
            Assert.That(index.parts.Length,Is.EqualTo(1),"Overview peaks never become downloadable recording parts");
            while(stack.Count>0)(stack.Pop() as IDisposable)?.Dispose();
        } finally {Set("closed",true);Object.DestroyImmediate(host);Object.DestroyImmediate(root);Time.timeScale=speed;}
    }
    [TestCase(351000L)] [TestCase(777000L)]
    public void UnevenZoomDurationsKeepEveryActivityBarAndGapTheSameWidth(long duration)
    {
        var root=new GameObject("Activity geometry fixture",typeof(RectTransform),typeof(Canvas));var view=View(root.transform);
        var parts=new List<Drive424RecordingPart>();
        for(int minute=0;minute*60000<duration;minute++) {
            var points=new Drive424RecordingActivity[60];
            for(int second=0;second<60;second++)points[second]=new Drive424RecordingActivity{second=second,close=5};
            parts.Add(new Drive424RecordingPart{startedAt=minute*60000,activity=points});
        }
        try {
            ViewType.GetMethod("SetHour").Invoke(view,new object[]{0L,new Drive424RecordingIndex{parts=parts.ToArray()}});
            var slider=root.GetComponentInChildren<Slider>();
            var timeline=Array.Find(slider.GetComponents<MonoBehaviour>(),item=>item.GetType().Name=="Drive424ReplayTimeline");
            timeline.GetType().GetMethod("SetWindow").Invoke(timeline,new object[]{0L,duration});
            var graphic=slider.transform.Find("Recorded activity").GetComponent<Graphic>();
            using(var vertices=new VertexHelper()) {
                graphic.GetType().GetMethod("OnPopulateMesh",Hidden,null,new[]{typeof(VertexHelper)},null).Invoke(graphic,new object[]{vertices});
                var mesh=new Mesh();vertices.FillMesh(mesh);var points=mesh.vertices;
                Assert.That(points.Length,Is.GreaterThan(100));
                foreach(var point in points)Assert.That(point.y,Is.InRange(graphic.rectTransform.rect.yMin,graphic.rectTransform.rect.yMax),"Activity peaks stay inside the compact graph, clear of the transport buttons");
                float width=points[2].x-points[0].x,gap=points[4].x-points[2].x;
                for(int i=4;i<points.Length;i+=4) {
                    Assert.That(points[i+2].x-points[i].x,Is.EqualTo(width).Within(.001),"The final cell must not become a clipped narrow bar");
                    Assert.That(points[i].x-points[i-2].x,Is.EqualTo(gap).Within(.001));
                }
                Object.DestroyImmediate(mesh);
            }
        } finally {Object.DestroyImmediate(root);}
    }
    [TestCase(0L,86400000L,"00:00,06:00,12:00,18:00,24:00",21600000L)]
    [TestCase(67260000L,8700000L,"19:00,20:00,21:00",3600000L)]
    [TestCase(67260000L,1200000L,"18:45,18:50,18:55,19:00",300000L)]
    [TestCase(67263000L,300000L,"18:42,18:44,18:46",120000L)]
    [TestCase(86100000L,300000L,"23:56,23:58,24:00",120000L)]
    public void ZoomLabelsUseRoundUtcBoundariesAtTheirActualPositionsWithoutSeeking(long start,long duration,string expected,long step)
    {
        var root=new GameObject("Rounded labels fixture",typeof(RectTransform),typeof(Canvas));
        int seeks=0;
        var view=Activator.CreateInstance(ViewType,new object[]{root.transform,(Action)(()=>{}),(Action<long>)(_=>seeks++),(Action<long>)(_=>{}),(Action)(()=>{})});
        const long day=1796688000000L;
        try {
            ViewType.GetMethod("SetHour").Invoke(view,new object[]{day,new Drive424RecordingIndex{parts=Array.Empty<Drive424RecordingPart>()}});
            var slider=root.GetComponentInChildren<Slider>();
            var timeline=Array.Find(slider.GetComponents<MonoBehaviour>(),item=>item.GetType().Name=="Drive424ReplayTimeline");
            timeline.GetType().GetMethod("SetWindow").Invoke(timeline,new object[]{day+start,duration});
            var ticks=(Text[])ViewType.GetField("ticks",Hidden).GetValue(view);
            var visible=new List<string>();int index=0;
            foreach(var tick in ticks) {
                if(!tick.gameObject.activeSelf)continue;
                visible.Add(tick.text);
                long at=((start+step-1)/step+index++)*step;
                Assert.That(tick.rectTransform.anchoredPosition.x,Is.EqualTo((at-start)*1832d/duration).Within(.01));
            }
            Assert.That(string.Join(",",visible),Is.EqualTo(expected));
            Assert.That(seeks,Is.Zero,"Changing label spacing never seeks or requests recordings");
            Assert.That(timeline.GetType().GetMethod("SelectedTime").Invoke(timeline,new object[]{123456f}),Is.EqualTo(day+start+123456),"Exact seeking does not snap to round labels");
        } finally {Object.DestroyImmediate(root);}
    }
    [Test] public void MalformedDayOverviewsCannotBecomeTimelineActivity()
    {
        var day=new Drive424RecordingDay{version=1,trackId="silverstone",day=0,stepSeconds=600,
            activity=new[]{new Drive424RecordingActivity{second=0,close=5}},raceStarts=Array.Empty<long>()};
        Assert.That(day.Valid("silverstone",0),Is.True);day.activity[0].close=float.NaN;Assert.That(day.Valid("silverstone",0),Is.False);
        day.activity[0].close=5;day.activity[0].second=1;Assert.That(day.Valid("silverstone",0),Is.False);
        day.activity[0].second=0;day.raceStarts=new[]{5L,4L};Assert.That(day.Valid("silverstone",0),Is.False);
    }
}
#endif
