using System;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    internal sealed class DrivingLapTimingView : IDisposable
    {
        const int RecentLaps = 3;
        const int LapsPerPage = 6;
        const int PanelWidth = Drive424TrafficDisplay.PanelWidth;
        const int TableWidth = 1240;
        static readonly Color Invalid = new Color32(255, 191, 127, 255);

        readonly DrivingLapTiming timing;
        readonly RectTransform summary;
        readonly Text lapNumber, clock, idealTime;
        readonly RectTransform summaryIdeal;
        readonly Text[] recentTitles = new Text[RecentLaps];
        readonly Text[] recentTimes = new Text[RecentLaps];
        readonly Text[] liveCells, idealCells;
        readonly Text[][] history = new Text[LapsPerPage][];
        readonly Text empty, pageLabel;
        readonly Button newer, older;
        int summaryCount = -1, tableCount = -1, clockTick = int.MinValue, visibleSector = -1, page;

        public readonly RectTransform Root, TrafficMount;
        public readonly Button Back;

        public DrivingLapTimingView(DrivingMenuStyle style, Transform launcherParent, Transform overlay, DrivingLapTiming timing, UnityAction back, float summaryTop = 14)
        {
            this.timing = timing;
            summary = DrivingMenuStyle.Rect(launcherParent, "Lap summary", 20, summaryTop, PanelWidth, 144);
            TrafficMount = DrivingMenuStyle.Rect(launcherParent, "Relative times mount", 20, summaryTop + 156,
                Drive424TrafficDisplay.PanelWidth, Drive424TrafficDisplay.PanelHeight);
            style.Fill(summary, DrivingMenuStyle.Background);
            style.Fill(DrivingMenuStyle.Rect(summary, "Live timing accent", 0, 0, 4, 70), DrivingMenuStyle.Accent);
            lapNumber = style.Label(summary, "", 16, 6, PanelWidth - 32, 25, 19, DrivingMenuStyle.Accent, FontStyle.Bold);
            clock = style.Label(summary, "", 16, 31, PanelWidth - 32, 36, 30, Color.white, FontStyle.Bold);
            for (int i = 0; i < RecentLaps; i++)
            {
                int y = 76 + i * 36;
                recentTitles[i] = style.Label(summary, "", 16, y, 165, 36, 20, Color.white);
                recentTimes[i] = style.Label(summary, "", 185, y, 145, 36, 21, Color.white, alignment: TextAnchor.MiddleRight);
            }
            summaryIdeal = DrivingMenuStyle.Rect(summary, "Ideal lap", 0, 76, PanelWidth, 52);
            style.Fill(DrivingMenuStyle.Rect(summaryIdeal, "Divider", 16, 4, PanelWidth - 32, 1), DrivingMenuStyle.Line);
            style.Label(summaryIdeal, "Ideal lap", 16, 10, 164, 32, 20, DrivingMenuStyle.Muted);
            idealTime = style.Label(summaryIdeal, "", 185, 10, 145, 32, 21, DrivingMenuStyle.Accent,
                FontStyle.Bold, TextAnchor.MiddleRight);

            Root = DrivingMenuStyle.Rect(overlay, "Lap times", 0, 0, TableWidth, 570);
            style.Fill(Root, DrivingMenuStyle.Background, true);
            style.Label(Root, "Lap times", 32, 18, 650, 52, 34, Color.white, FontStyle.Bold);
            Back = style.Button(Root, "Back to menu", TableWidth - 220, 20, 188, 48, back);
            style.Fill(DrivingMenuStyle.Rect(Root, "Header divider", 32, 82, TableWidth - 64, 2), DrivingMenuStyle.Line);
            var header = Row(style, 94, DrivingMenuStyle.Muted);
            header[0].text = "Lap";
            header[1].text = "Total";
            for (int i = 0; i < timing.SectorCount; i++) header[i + 2].text = $"S{i + 1}";
            liveCells = Row(style, 137, DrivingMenuStyle.Accent, true);
            empty = style.Label(Root, "No completed laps", 44, 200, 500, 38, 23, DrivingMenuStyle.Muted);
            for (int i = 0; i < history.Length; i++)
                history[i] = Row(style, 186 + i * 43, Color.white);
            style.Fill(DrivingMenuStyle.Rect(Root, "Ideal divider", 32, 448, TableWidth - 64, 1), DrivingMenuStyle.Line);
            idealCells = Row(style, 456, DrivingMenuStyle.Accent);
            newer = style.Button(Root, "Newer", 32, 510, 132, 44, () => ChangePage(-1));
            older = style.Button(Root, "Older", 176, 510, 132, 44, () => ChangePage(1));
            pageLabel = style.Label(Root, "", 328, 510, 600, 44, 20, DrivingMenuStyle.Muted);
            Update(false);
        }

        Text[] Row(DrivingMenuStyle style, int y, Color color, bool live = false)
        {
            var row = DrivingMenuStyle.Rect(Root, "Timing row", 32, y, TableWidth - 64, 40);
            if (live) style.Fill(row, DrivingMenuStyle.ButtonColor);
            var cells = new Text[timing.SectorCount + 2];
            cells[0] = style.Label(row, "", 12, 0, 194, 40, 22, color);
            cells[1] = style.Label(row, "", 208, 0, 111, 40, 22, color, FontStyle.Bold, TextAnchor.MiddleRight);
            float width = (TableWidth - 64 - 338f) / timing.SectorCount;
            for (int i = 0; i < timing.SectorCount; i++)
                cells[i + 2] = style.Label(row, "", 328 + i * width, 0, width - 5, 40, 19, color,
                    alignment: TextAnchor.MiddleRight);
            return cells;
        }

        public void ShowSummary(bool show)
        {
            summary.gameObject.SetActive(show);
            TrafficMount.gameObject.SetActive(show);
        }

        public void Open()
        {
            page = 0;
            tableCount = -1;
            visibleSector = -1;
            Update(true);
        }

        public void Update(bool tableOpen)
        {
            int count = timing.Completed.Count;
            if (count != summaryCount)
            {
                summaryCount = count;
                lapNumber.text = $"Lap {count + 1}";
                int visible = Math.Min(count, RecentLaps);
                for (int i = 0; i < RecentLaps; i++)
                {
                    recentTitles[i].gameObject.SetActive(i < visible);
                    recentTimes[i].gameObject.SetActive(i < visible);
                    if (i >= visible) continue;
                    int index = count - 1 - i;
                    var lap = timing.Completed[index];
                    recentTitles[i].text = LapLabel(index + 1, lap.Valid);
                    recentTitles[i].color = lap.Valid ? DrivingMenuStyle.Muted : Invalid;
                    recentTimes[i].text = Format(lap.Total);
                }
                summaryIdeal.anchoredPosition = new Vector2(0, -76 - 36 * visible);
                summary.sizeDelta = new Vector2(PanelWidth, 128 + 36 * visible);
                TrafficMount.anchoredPosition = summary.anchoredPosition - new Vector2(0, summary.sizeDelta.y + 12);
                idealTime.text = Format(timing.IdealTime);
            }

            float elapsed = timing.Elapsed;
            int tick = float.IsNaN(elapsed) ? -1 : Mathf.FloorToInt(elapsed * 10);
            if (clockTick != tick)
            {
                clockTick = tick;
                clock.text = tick < 0 ? "—" : FormatTicks(tick, 10, 1);
            }

            if (!tableOpen) return;
            if (count != tableCount)
            {
                tableCount = count;
                RefreshHistory();
                liveCells[0].text = $"Lap {count + 1} · Live";
                idealCells[0].text = "Ideal lap";
                idealCells[1].text = Format(timing.IdealTime);
                for (int i = 0; i < timing.SectorCount; i++)
                    idealCells[i + 2].text = Format(timing.IdealSplits[i]);
            }

            liveCells[1].text = clock.text;
            int sector = timing.CurrentSector;
            if (sector == visibleSector) return;
            visibleSector = sector;
            for (int i = 0; i < timing.SectorCount; i++)
            {
                liveCells[i + 2].text = i < sector ? Format(timing.CurrentSplit(i)) : "—";
                liveCells[i + 2].color = i < sector && !timing.IsCurrentSplitValid(i) ? Invalid : DrivingMenuStyle.Accent;
            }
        }

        void ChangePage(int step)
        {
            page += step;
            RefreshHistory();
        }

        void RefreshHistory()
        {
            int count = timing.Completed.Count;
            int newest = count - page * LapsPerPage;
            int visible = Math.Min(newest, LapsPerPage);
            for (int i = 0; i < history.Length; i++)
            {
                var cells = history[i];
                cells[0].transform.parent.gameObject.SetActive(i < visible);
                if (i >= visible) continue;
                int index = newest - i - 1;
                var lap = timing.Completed[index];
                cells[0].text = LapLabel(index + 1, lap.Valid);
                cells[0].color = lap.Valid ? Color.white : Invalid;
                cells[1].text = Format(lap.Total);
                for (int split = 0; split < timing.SectorCount; split++)
                {
                    cells[split + 2].text = Format(lap.Splits[split]);
                    cells[split + 2].color = lap.ValidSplits[split] ? Color.white : Invalid;
                }
            }
            empty.gameObject.SetActive(count == 0);
            newer.interactable = page > 0;
            older.interactable = newest > LapsPerPage;
            pageLabel.text = count == 0 ? "" : $"Laps {newest - visible + 1}–{newest} of {count}";
        }

        static string LapLabel(int number, bool valid) => valid ? $"Lap {number}" : $"Lap {number} · Invalid";
        static string Format(float seconds) => float.IsNaN(seconds) ? "—" : FormatTicks(Mathf.RoundToInt(seconds * 1000), 1000, 3);
        static string FormatTicks(int ticks, int perSecond, int decimals) =>
            $"{ticks / (perSecond * 60)}:{ticks / perSecond % 60:00}.{(ticks % perSecond).ToString(decimals == 1 ? "0" : "000")}";

        public void Dispose()
        {
            if (summary) UnityEngine.Object.Destroy(summary.gameObject);
            if (TrafficMount) UnityEngine.Object.Destroy(TrafficMount.gameObject);
            if (Root) UnityEngine.Object.Destroy(Root.gameObject);
        }
    }
}
