using System;
using Perrinn.Drive424;
using Perrinn424.UI;
using Perrinn424.TelemetryLapSystem;
using UnityEngine;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    internal sealed class SpecialTestReplayView
    {
        readonly RectTransform panel;
        readonly Text countLabel, status;
        readonly Button less, more, add, remove, back;
        internal Action<bool> VisibilityChanged;
        Drive424LiveConnection connection;
        int count = 1;
        string competitionId;
        public bool Visible => panel.gameObject.activeSelf;

        internal SpecialTestReplayView(RectTransform section, DrivingMenuStyle style, float height)
        {
            panel = DrivingMenuStyle.Rect(section, "Replay bots", 0, 0, 820, height);
            style.Fill(panel, DrivingMenuStyle.Background);
            style.Label(panel, "Replay bots", 32, 24, 756, 46, 32, Color.white);
            style.Label(panel, "Opponents", 32, 110, 320, 48, 23, Color.white);
            less = style.Button(panel, "−", 400, 110, 64, 48, () => { count--; Refresh(); });
            countLabel = style.Label(panel, "1", 474, 110, 160, 48, 25, Color.white);
            countLabel.alignment = TextAnchor.MiddleCenter;
            more = style.Button(panel, "+", 644, 110, 64, 48, () => { count++; Refresh(); });
            status = style.Label(panel, "", 32, 184, 756, 72, 21, DrivingMenuStyle.Muted);
            add = style.Button(panel, "Add bots", 32, 280, 350, 52, () => {
                connection?.Replay?.Request(count, competitionId); Refresh();
            }, true);
            remove = style.Button(panel, "Remove my bots", 402, 280, 386, 52, () => {
                connection?.Replay?.Request(0, ""); Refresh();
            });
            style.Button(panel, "Refresh", 548, 354, 240, 48, () => {
                connection?.Replay?.Refresh(); Refresh();
            });
            back = style.Button(panel, "Back to special tests", 32, height - 74, 350, 46, () => Hide());
            panel.gameObject.SetActive(false);
        }

        internal void Open()
        {
            var runtime = UnityEngine.Object.FindObjectOfType<Drive424LiveRuntime>();
            connection = runtime && runtime.Running ? runtime.Connection : null;
            competitionId = Drive424LapSession.Current?.competition?.id;
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(competitionId) && runtime)
                competitionId = Drive424ReplayEditorReference.Identity(runtime.GetComponent<Perrinn424CarController>());
#endif
            panel.gameObject.SetActive(true);
            VisibilityChanged?.Invoke(true);
            connection?.Replay?.Refresh();
            Refresh();
            if (UnityEngine.EventSystems.EventSystem.current)
                UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(back.gameObject);
        }

        internal void Hide() { panel.gameObject.SetActive(false); connection = null; VisibilityChanged?.Invoke(false); }

        internal void Refresh()
        {
            if (!Visible) return;
            var replay = connection?.Running == true ? connection.Replay : null;
            int maximum = Math.Min(9, replay?.Available ?? 0);
            count = Math.Max(1, Math.Min(count, maximum));
            bool ready = replay != null && replay.Admin && replay.Fresh && !replay.Busy;
            countLabel.text = count.ToString();
            less.interactable = ready && count > 1;
            more.interactable = ready && count < maximum;
            add.interactable = ready && maximum > 0 && !string.IsNullOrEmpty(competitionId);
            remove.interactable = ready && replay.Count > 0;
            status.text = replay == null ? "Join a session first" : replay.Status
                ?? (!replay.Fresh ? "Refresh session availability" : !replay.Admin ? "Admin required"
                : string.IsNullOrEmpty(competitionId) ? "Reference identity unavailable"
                : replay.Count > 0 ? replay.Count + " bots active · " + maximum + " places available" : maximum == 0 ? "Session full"
                : maximum + " places available");
        }
    }
}
