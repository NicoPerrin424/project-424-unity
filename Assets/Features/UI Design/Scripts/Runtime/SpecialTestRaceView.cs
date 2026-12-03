using System;
using System.Linq;
using Perrinn.Drive424;
using Perrinn424.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    internal sealed class SpecialTestRaceView
    {
        internal const float Height = 700;
        static readonly Color Error = new Color32(203, 126, 126, 255);
        readonly RectTransform panel;
        readonly Text chosen, listLabel, pageLabel, currentTime;
        readonly Button earlier, later, add, previous, next, back;
        readonly Button[] remove = new Button[6];
        readonly Text[] times = new Text[6];
        readonly long[] rows = new long[6];
        Drive424LiveConnection connection;
        long selected, pendingSelection;
        int page;
        internal Action<bool> VisibilityChanged;
        public bool Visible => panel.gameObject.activeSelf;
        internal SpecialTestRaceView(RectTransform section, DrivingMenuStyle style)
        {
            panel = DrivingMenuStyle.Rect(section, "Race starts", 0, 0, 820, Height);
            style.Fill(panel, DrivingMenuStyle.Background);
            style.Label(panel, "Race starts", 32, 24, 350, 46, 32, Color.white);
            currentTime = style.Label(panel, "Current local time", 32, 76, 360, 24, 21, DrivingMenuStyle.Muted,
                alignment: TextAnchor.MiddleRight);
            earlier = style.Button(panel, "Earlier start", 32, 112, 56, 48, () => Move(-1));
            earlier.GetComponentInChildren<Text>().text = "−";
            chosen = style.Label(panel, "—", 104, 112, 400, 48, 23, Color.white, alignment: TextAnchor.MiddleCenter);
            later = style.Button(panel, "Later start", 520, 112, 56, 48, () => Move(1));
            later.GetComponentInChildren<Text>().text = "+";
            add = style.Button(panel, "Add start", 592, 112, 196, 48, () => {
                if (connection?.RaceMenu?.Change(selected, false) == true) pendingSelection = selected;
                Refresh();
            }, true);
            listLabel = style.Label(panel, "Upcoming", 32, 180, 756, 32, 21, DrivingMenuStyle.Muted);
            for (int i = 0; i < rows.Length; i++) {
                int row = i;
                times[i] = style.Label(panel, "", 32, 222 + i * 52, 520, 44, 23, Color.white);
                remove[i] = style.Button(panel, "Remove start " + (i + 1), 592, 222 + i * 52, 196, 44,
                    () => { connection?.RaceMenu?.Change(rows[row], true); Refresh(); });
            }
            previous = style.Button(panel, "Previous starts", 32, 552, 196, 44, () => { page--; Refresh(); });
            previous.GetComponentInChildren<Text>().text = "Previous";
            pageLabel = style.Label(panel, "", 244, 552, 332, 44, 21, DrivingMenuStyle.Muted, alignment: TextAnchor.MiddleCenter);
            next = style.Button(panel, "Next starts", 592, 552, 196, 44, () => { page++; Refresh(); });
            next.GetComponentInChildren<Text>().text = "Next";
            back = DrivingMenuBackButton.Create(style, panel, () => Hide(), "Back to special tests");
            panel.gameObject.SetActive(false);
        }
        internal void Open()
        {
            var runtime = UnityEngine.Object.FindObjectOfType<Drive424LiveRuntime>();
            connection = runtime && runtime.Running ? runtime.Connection : null;
            selected = pendingSelection = 0; page = 0; panel.gameObject.SetActive(true); VisibilityChanged?.Invoke(true);
            connection?.RaceMenu?.Open(); Refresh();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(back.gameObject);
        }
        internal void Hide() { panel.gameObject.SetActive(false); connection = null; VisibilityChanged?.Invoke(false); }
        static string Format(long time)
        {
            var local = DateTimeOffset.FromUnixTimeMilliseconds(time).ToLocalTime();
            return local.ToString("ddd") + " " + local.ToString("t");
        }
        static long First(Drive424RaceMenuControl control) => (long)Math.Ceiling((control.Now + 90000) / 300000d) * 300000;
        static long Available(Drive424RaceMenuControl control, long candidate, int direction = 1)
        {
            if (control?.Fresh != true) return 0;
            long first = First(control);
            for (int i = 0; i <= 96 && candidate >= first && candidate + 3000 < control.ExpiresAt; i++, candidate += direction * 300000)
                if (!control.Starts.Contains(candidate)) return candidate;
            return 0;
        }
        void Move(int direction)
        {
            long candidate = Available(connection?.RaceMenu, selected + direction * 300000, direction);
            if (candidate != 0) selected = candidate;
            Refresh();
        }
        internal void Refresh()
        {
            if (!Visible) return;
            var control = connection?.Running == true ? connection.RaceMenu : null;
            control?.Tick(true);
            bool fresh = control?.Fresh == true, ready = fresh && control.Admin && !control.Busy;
            long now = fresh ? control.Now : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            currentTime.text = Format(now);
            if (fresh && pendingSelection != 0 && !control.Changing) {
                if (control.Action == "add" && control.ActionStart == pendingSelection && control.Result == 1 && control.Starts.Contains(pendingSelection))
                    selected = Available(control, Math.Max(First(control), pendingSelection + 300000));
                pendingSelection = 0;
            }
            if (fresh && selected < First(control)) selected = Available(control, First(control));
            chosen.text = fresh && selected != 0 ? Format(selected) : "—";
            earlier.interactable = ready && selected != 0 && Available(control, selected - 300000, -1) != 0;
            later.interactable = ready && selected != 0 && Available(control, selected + 300000) != 0;
            add.interactable = ready && selected != 0 && selected + 3000 < control.ExpiresAt && control.Starts.Length < 96 && !control.Starts.Contains(selected);
            bool adding = control?.Action == "add";
            bool addFailed = adding && control.Result >= 3;
            add.GetComponentInChildren<Text>().text = adding && control.Changing ? "Adding…" : addFailed ? (control.Result == 8 ? "Unconfirmed" : "Add failed") : "Add start";
            add.GetComponentInChildren<Text>().color = addFailed ? Error : Color.white;
            listLabel.text = control == null ? "Session unavailable" : !fresh ? (control.Busy ? "Upcoming…" : "Upcoming unavailable")
                : !control.Admin ? "Admin required" : "Upcoming";
            listLabel.color = control == null || !fresh && !control.Busy ? Error : DrivingMenuStyle.Muted;
            long[] starts = control?.Starts.Where(time => !fresh || time > now).ToArray() ?? Array.Empty<long>();
            int pages = Math.Max(1, (starts.Length + 5) / 6); page = Math.Max(0, Math.Min(page, pages - 1));
            for (int i = 0; i < rows.Length; i++) {
                int index = page * 6 + i; bool exists = index < starts.Length;
                rows[i] = exists ? starts[index] : 0;
                times[i].text = exists ? Format(rows[i]) : i == 0 && fresh && starts.Length == 0 ? "No scheduled starts" : "";
                if (!exists && EventSystem.current && EventSystem.current.currentSelectedGameObject == remove[i].gameObject)
                    EventSystem.current.SetSelectedGameObject(back.gameObject);
                remove[i].gameObject.SetActive(exists);
                remove[i].interactable = ready && rows[i] > now;
                bool active = control?.Action == "remove" && control.ActionStart == rows[i];
                var label = remove[i].GetComponentInChildren<Text>();
                label.text = active && control.Changing ? "Removing…" : active && control.Result >= 3 ? (control.Result == 8 ? "Unconfirmed" : "Remove failed") : "Remove";
                label.color = active && control.Result >= 3 ? Error : Color.white;
            }
            previous.gameObject.SetActive(pages > 1); next.gameObject.SetActive(pages > 1);
            previous.interactable = page > 0; next.interactable = page < pages - 1;
            pageLabel.text = starts.Length > 6 ? (page + 1) + " / " + pages : "";
        }
    }
}
