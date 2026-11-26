#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

public class Drive424ReplayDatePickerTests
{
    [UnityTest]
    public IEnumerator DateRowsFitTheirLabelsAndRetainedDatesCanBeSelected()
    {
        yield return new EnterPlayMode();
        yield return CheckDates();
        yield return new ExitPlayMode();
    }
    IEnumerator CheckDates()
    {
        var root = new GameObject("Replay date test", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var events = new GameObject("Replay date events", typeof(EventSystem));
        var type = typeof(Perrinn424.UI.UserInterfaceController).Assembly.GetType("Perrinn424.UI.Drive424ReplayView", true);
        long selected = -1;
        var view = (IDisposable)Activator.CreateInstance(type, new object[] {root.transform, (Action)(()=>{}),
            (Action<long>)(_=>{}), (Action<long>)(at=>selected=at), (Action)(()=>{})});
        try {
            var date = root.GetComponentInChildren<Dropdown>(true);
            Assert.That(date, Is.Not.Null, "Constructed replay must contain its date control");
            yield return null; // Let the dropdown initialise its tween runner before opening.
            date.Show();yield return null;yield return null;Canvas.ForceUpdateCanvases();
            var list = date.transform.Find("Dropdown List");
            var choices = list.GetComponentsInChildren<Toggle>();
            Assert.That(choices.Length, Is.EqualTo(91));
            var yesterday = choices[1].GetComponentInChildren<Text>();
            Assert.That(yesterday.rectTransform.rect.height, Is.GreaterThanOrEqualTo(yesterday.preferredHeight),
                "Date rows must fit their text; the default 20px row clips a 22px label completely");
            choices[0].OnMove(new AxisEventData(EventSystem.current){moveDir=MoveDirection.Down});
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(choices[1].gameObject));
            choices[1].OnSubmit(new BaseEventData(EventSystem.current));
            Assert.That(selected, Is.EqualTo(new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-1),TimeSpan.Zero).ToUnixTimeMilliseconds()));
            yield return new WaitForSecondsRealtime(.2f);
            date.Show();yield return null;
            list=date.transform.Find("Dropdown List");
            var scroll=list.GetComponent<ScrollRect>();scroll.verticalNormalizedPosition=0;
            yield return null;Canvas.ForceUpdateCanvases();
            var oldest=list.GetComponentsInChildren<Toggle>().Last();
            oldest.OnSubmit(new BaseEventData(EventSystem.current));
            Assert.That(selected, Is.EqualTo(new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-90),TimeSpan.Zero).ToUnixTimeMilliseconds()));
            yield return new WaitForSecondsRealtime(.2f);
            date.Show();yield return null;
            date.OnCancel(new BaseEventData(EventSystem.current));
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(date.transform.Find("Dropdown List"), Is.Null);
        } finally {view.Dispose();UnityEngine.Object.Destroy(root);UnityEngine.Object.Destroy(events);}
    }
}
#endif
