using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    // Shared monitor/VR page. The driving connection owns authority and request limits.
    internal sealed class DrivingSessionView
    {
        public const int Height = 560;
        public readonly RectTransform Root;
        public readonly Button Back;
        public readonly Button[] Buttons;
        readonly Button toggle;
        readonly Text state, actionLabel, availability;
        readonly Text[] counts = new Text[4];
        Drive424LiveRuntime runtime;
        Drive424RecoveryClient watching;
        public bool IsOpen => Root.gameObject.activeSelf;

        public DrivingSessionView(DrivingMenuStyle style, Transform parent, UnityAction back)
        {
            Root = DrivingMenuStyle.Rect(parent, "Session", 0, 0, 820, Height);
            style.Fill(Root, DrivingMenuStyle.Background, true);
            style.Label(Root, "Session", 32, 24, 756, 48, 34, Color.white, FontStyle.Bold);
            state = style.Label(Root, "", 32, 88, 756, 40, 25, Color.white);
            toggle = style.Button(Root, "Leave session", 32, 144, 756, 64, Toggle);
            actionLabel = toggle.GetComponentInChildren<Text>();
            string[] names = { "Nordschleife", "Silverstone", "Le Mans", "Goodwood" };
            for (int i = 0; i < names.Length; i++) {
                style.Label(Root, names[i], 32, 232 + i * 44, 560, 40, 24, Color.white);
                counts[i] = style.Label(Root, "—", 608, 232 + i * 44, 180, 40, 24, DrivingMenuStyle.Muted,
                    alignment: TextAnchor.MiddleRight);
            }
            availability = style.Label(Root, "", 32, 416, 756, 64, 22, DrivingMenuStyle.Muted);
            Back = style.Button(Root, DrivingMenu.BackLabel, 32, 484, 756, 52, back);
            Buttons = Root.GetComponentsInChildren<Button>(true);
            Root.gameObject.SetActive(false);
        }

        public void Open() { Root.gameObject.SetActive(true); Tick(); }
        public void Close() { Root.gameObject.SetActive(false); Tick(); }

        public void Tick()
        {
            if (!IsOpen) {
                watching?.PollStatus(false, Drive424PairClient.Now); watching = null; return;
            }
            if (!runtime) {
                var car = Drive424DrivingVehicle.Resolve(Camera.main);
                runtime = car ? car.GetComponent<Drive424LiveRuntime>() : null;
            }
            var connection = runtime ? runtime.Connection : null;
            var control = connection?.SessionControl;
            if (watching != control) { watching?.PollStatus(false, Drive424PairClient.Now); watching = control; }
            control?.PollStatus(IsOpen, Drive424PairClient.Now);
            bool solo = connection == null || connection.Suspended || !connection.Running;
            state.text = solo ? "Driving solo" : connection.Authorized ? "Session connected"
                : control?.Joining == true ? "Joining session…" : "Reconnecting…";
            actionLabel.text = solo ? "Join session" : "Leave session";
            toggle.interactable = connection?.CanManageSession == true
                && (!solo || control.Requests < 100 && control.Rejoins < 12);
            var current = control?.Session;
            var cars = control?.StatusKnown == true ? current?.counts : null;
            int[] values = cars == null ? null : new[] { cars.nordschleife, cars.silverstone, cars.leMans, cars.goodwood };
            for (int i = 0; i < counts.Length; i++) counts[i].text = values == null ? "—"
                : values[i] + (values[i] == 1 ? " car" : " cars");
            availability.text = connection?.CanManageSession != true ? "Start a new drive from Drive 424 to connect."
                : control.Notice ?? (control.StatusKnown && current == null ? "No live session"
                : control.StatusKnown && cars != null ? "" : control.StatusFailed ? "Session availability unavailable" : "Checking session…");
        }

        void Toggle()
        {
            if (!runtime) return;
            if (runtime.Connection?.Suspended == true) runtime.JoinSession();
            else runtime.LeaveSession();
            Tick();
        }
    }
}
