using System;
using Perrinn.Drive424;
using Perrinn424.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    internal sealed class SpecialTestGraphicsView
    {
        readonly RectTransform panel;
        readonly Text status, captureStatus;
        readonly Text[] values = new Text[5], defaults = new Text[5];
        readonly Button[] less = new Button[5], more = new Button[5];
        readonly Button lighter, restore, refresh, back;
        readonly Button record, folder;
        Drive424GraphicsTests tests;
        Drive424PerformanceCapture capture;
        internal Action<bool> VisibilityChanged;
        internal bool Visible => panel.gameObject.activeSelf;
        internal const float Height = 820;

        internal SpecialTestGraphicsView(RectTransform section, DrivingMenuStyle style)
        {
            panel = DrivingMenuStyle.Rect(section, "Graphics tests", 0, 0, 820, Height);
            style.Fill(panel, DrivingMenuStyle.Background);
            style.Label(panel, "Graphics tests", 32, 24, 500, 46, 32, Color.white);
            style.Label(panel, "Applies immediately · This session only", 32, 76, 756, 32, 20, DrivingMenuStyle.Muted);
            string[] names = { "Anti-aliasing", "Shadows", "Shadow resolution", "Shadow distance", "Shadow cascades" };
            for (int i = 0; i < names.Length; i++) {
                int row = i;
                float y = 126 + 70 * i;
                style.Label(panel, names[i], 32, y, 300, 48, 23, Color.white);
                less[i] = style.Button(panel, "−", 350, y, 60, 48, () => Adjust(row, -1));
                less[i].name = "Decrease " + names[i];
                values[i] = style.Label(panel, "", 422, y, 294, 30, 23, Color.white, alignment: TextAnchor.MiddleCenter);
                defaults[i] = style.Label(panel, "", 422, y + 30, 294, 20, 16, DrivingMenuStyle.Muted,
                    alignment: TextAnchor.MiddleCenter);
                more[i] = style.Button(panel, "+", 728, y, 60, 48, () => Adjust(row, 1));
                more[i].name = "Increase " + names[i];
            }
            lighter = style.Button(panel, "Lighter graphics", 32, 486, 350, 48, () => { if (tests) tests.Lighter(); Refresh(); });
            restore = style.Button(panel, "Restore defaults", 402, 486, 386, 48, () => { if (tests) tests.Restore(); Refresh(); });
            status = style.Label(panel, "", 32, 550, 500, 56, 20, DrivingMenuStyle.Muted);
            refresh = style.Button(panel, "Refresh access", 548, 550, 240, 48, RefreshAccess);
            record = style.Button(panel, "Record performance · 6 min", 32, 614, 386, 48, () => {
                if (capture) {
                    if (capture.Recording) capture.Stop();
                    else capture.Begin(tests);
                }
                Refresh();
            });
            folder = style.Button(panel, "Open reports folder", 438, 614, 350, 48, () => {
                if (capture && capture.SavedPath != null)
                    Application.OpenURL(new Uri(Drive424PerformanceCapture.DirectoryPath).AbsoluteUri);
            });
            captureStatus = style.Label(panel, "", 32, 674, 756, 56, 20, DrivingMenuStyle.Muted);
            back = DrivingMenuBackButton.Create(style, panel, () => Hide(), "Back to special tests");
            panel.gameObject.SetActive(false);
        }

        internal void Open()
        {
            tests = Drive424GraphicsTests.Find();
            capture = Drive424PerformanceCapture.Find(tests);
            panel.gameObject.SetActive(true);
            VisibilityChanged?.Invoke(true);
            RefreshAccess();
            EventSystem.current?.SetSelectedGameObject(back.gameObject);
        }

        internal void Hide()
        {
            panel.gameObject.SetActive(false);
            VisibilityChanged?.Invoke(false);
        }

        void RefreshAccess()
        {
            if (!tests) tests = Drive424GraphicsTests.Find();
            if (!capture) capture = Drive424PerformanceCapture.Find(tests);
            if (tests) tests.Access?.Refresh();
            Refresh();
        }

        void Adjust(int row, int direction)
        {
            if (tests) tests.Adjust((Drive424GraphicsOption)row, direction);
            Refresh();
        }

        internal void Refresh()
        {
            if (!Visible) return;
            bool allowed = tests && tests.Allowed;
            bool shadows = QualitySettings.shadows != ShadowQuality.Disable;
            for (int i = 0; i < values.Length; i++) {
                var option = (Drive424GraphicsOption)i;
                float current = Drive424GraphicsSettings.Current(option);
                values[i].text = Format(option, current);
                defaults[i].text = tests ? "Default " + Format(option, tests.Settings.Default(option)) : "";
                bool enabled = allowed && (i < 2 || shadows);
                less[i].interactable = enabled && tests.Settings.CanAdjust(option, -1);
                more[i].interactable = enabled && tests.Settings.CanAdjust(option, 1);
            }
            lighter.interactable = allowed;
            restore.interactable = tests && tests.Settings.Changed;
            var access = tests ? tests.Access : null;
            refresh.interactable = access != null && !access.Busy;
            bool recording = capture && capture.Recording;
            record.interactable = recording || (allowed && capture && !capture.Saving);
            record.GetComponentInChildren<Text>().text = recording ? "Stop performance recording" : "Record performance · 6 min";
            folder.interactable = capture && capture.SavedPath != null;
            int elapsed = capture ? capture.ElapsedSeconds : 0;
            captureStatus.text = !capture ? "" : recording ? $"Recording · {elapsed / 60}:{elapsed % 60:00} / 6:00 · Return to driving"
                : capture.Saving ? "Saving performance report…" : capture.Error != null ? capture.Error
                : capture.SavedPath != null ? "Saved in Documents/PERRINN/Drive424/Diagnostics"
                : "One local report · Stops after six minutes or when driving ends";
            status.text = access == null ? "Join a live session to verify admin access"
                : access.Busy ? "Checking admin access…" : !access.Fresh ? "Refresh to verify admin access"
                : !access.Admin ? "Admin required" : tests.Settings.Changed ? "Graphics test active" : "Default graphics";
        }

        static string Format(Drive424GraphicsOption option, float value)
        {
            switch (option) {
                case Drive424GraphicsOption.AntiAliasing: return value == 0 ? "Off" : value + "× MSAA";
                case Drive424GraphicsOption.Shadows: return new[] { "Off", "Hard", "Hard & soft" }[(int)value];
                case Drive424GraphicsOption.ShadowResolution: return new[] { "Low", "Medium", "High", "Very high" }[(int)value];
                case Drive424GraphicsOption.ShadowDistance: return value.ToString("0.#") + " m";
                case Drive424GraphicsOption.ShadowCascades: return value <= 1 ? "No splits" : value.ToString("0");
                default: throw new ArgumentOutOfRangeException(nameof(option));
            }
        }
    }
}
