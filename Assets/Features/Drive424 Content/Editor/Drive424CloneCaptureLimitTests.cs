#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Perrinn.Drive424;
public sealed class Drive424CloneCaptureLimitTests
{
    [UnityTest] public IEnumerator TimeLimitSavesACompleteCaptureAndExplainsWhyItStopped()
    {
        var root=new GameObject("Inactive capture limit test");root.SetActive(false);
        string path=null;
        try {
            var session=root.AddComponent<Drive424LiveRuntime>();
            var capture=root.AddComponent<Drive424CloneCapture>();capture.Begin(session);
            Assert.That(Drive424CloneCapture.MaximumSeconds,Is.EqualTo(1200));
            typeof(Drive424CloneCapture).GetField("start",BindingFlags.Instance|BindingFlags.NonPublic)
                .SetValue(capture,Drive424PairClient.Now-1201);
            var tick=typeof(Drive424CloneCapture).GetMethod("LateUpdate",BindingFlags.Instance|BindingFlags.NonPublic);
            tick.Invoke(capture,null);
            Assert.That(capture.Recording,Is.False);Assert.That(capture.StopReason,Is.EqualTo("Twenty-minute limit reached"));
            double deadline=Drive424PairClient.Now+5;
            while(capture.SavedPath==null && Drive424PairClient.Now<deadline){yield return null;tick.Invoke(capture,null);}
            path=capture.SavedPath;Assert.That(path,Is.Not.Null,capture.Status);
            string text=System.IO.File.ReadAllText(path);Assert.That(text,Does.Contain("\"kind\":\"end\""));
        } finally {Object.DestroyImmediate(root);if(path!=null)System.IO.File.Delete(path);}
    }
}
#endif
