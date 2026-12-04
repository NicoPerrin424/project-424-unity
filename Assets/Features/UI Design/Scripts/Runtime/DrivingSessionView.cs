using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VehiclePhysics.UI;

namespace Perrinn424.UI
{
    // Session actions share the menu; the connection retains authority and request limits.
    internal sealed class DrivingSessionView
    {
        public const int Height = 700;
        public readonly RectTransform Root;
        public readonly Button[] Buttons;
        readonly DrivingMenu menu;
        readonly SpecialTestReplayView bots;
        readonly SpecialTestRaceView races;
        Drive424LiveRuntime runtime;
        Drive424RecoveryClient watching;
        Drive424ReplayControl checkedAccess;
        public bool IsOpen => Root.gameObject.activeSelf;

        public DrivingSessionView(DrivingMenuStyle style, Transform parent, DrivingMenu menu, UnityAction back)
        {
            this.menu = menu;
            Root = DrivingMenuStyle.Rect(parent, "Session controls", 0, 0, 820, Height);
            bots = new SpecialTestReplayView(Root, style, Height);
            races = new SpecialTestRaceView(Root, style);
            bots.VisibilityChanged = visible => { if (!visible && IsOpen) back(); };
            races.VisibilityChanged = visible => { if (!visible && IsOpen) back(); };
            Buttons = Root.GetComponentsInChildren<Button>(true);
            Root.gameObject.SetActive(false);
        }

        public void OpenBots() { Root.gameObject.SetActive(true); bots.Open(); }
        public void OpenRaces() { Root.gameObject.SetActive(true); races.Open(); }
        public void Close()
        {
            Root.gameObject.SetActive(false);
            bots.Hide(); races.Hide();
            watching?.PollStatus(false, Drive424PairClient.Now); watching = null; checkedAccess = null;
        }

        public void Tick()
        {
            if (!menu.SessionOpen && !IsOpen) {
                watching?.PollStatus(false, Drive424PairClient.Now); watching = null; checkedAccess = null;
                return;
            }
            if (!runtime) {
                var car = Drive424DrivingVehicle.Resolve(Camera.main);
                runtime = car ? car.GetComponent<Drive424LiveRuntime>() : null;
            }
            var connection = runtime ? runtime.Connection : null;
            var control = connection?.SessionControl;
            bool open = menu.SessionOpen;
            if (watching != control) { watching?.PollStatus(false, Drive424PairClient.Now); watching = control; }
            control?.PollStatus(open, Drive424PairClient.Now);
            // One explicit availability request per Session opening; never poll bot access.
            if (!open) checkedAccess = null;
            else if (connection?.Authorized == true && checkedAccess != connection.Replay) {
                checkedAccess = connection.Replay; checkedAccess?.Refresh();
            }
            bool solo = connection == null || connection.Suspended || !connection.Running;
            string label = connection?.CanManageSession != true ? "Join session unavailable"
                : control?.Notice != null ? "Session unconfirmed"
                : control?.Joining == true ? "Joining session…"
                : solo ? "Join session" : "Exit session";
            var cars = control?.StatusKnown == true ? control.Session?.counts : null;
            int[] values = cars == null ? null : new[] { cars.nordschleife, cars.silverstone, cars.leMans, cars.goodwood };
            menu.SetSessionState(label, connection?.CanManageSession == true
                && (!solo || control.Requests < 100 && control.Rejoins < 12), connection?.Replay?.Admin == true,
                values, connection?.CanManageSession != true || control?.StatusFailed == true);
            bots.Refresh(); races.Refresh();
        }

        public void Toggle()
        {
            if (!runtime) return;
            if (runtime.Connection?.Suspended == true) runtime.JoinSession();
            else runtime.LeaveSession();
            Tick();
        }
    }
}
