using System;
using Perrinn424;
using Perrinn424.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    internal sealed class SpecialTestLapPlanView
    {
        const int RowsPerColumn = 6;
        const int MaximumLaps = Drive424TestPlan.MaximumLaps;
        readonly Drive424TestPlan steeringPreview = new Drive424TestPlan(Drive424TestKind.Steering);
        readonly Drive424TestPlan gripPreview = new Drive424TestPlan(Drive424TestKind.TrackGrip);
        readonly Text[] lapLabels = new Text[MaximumLaps];
        readonly Button[] selectors = new Button[MaximumLaps];
        readonly Text[] modelLabels = new Text[MaximumLaps];
        readonly Button[] remove = new Button[MaximumLaps];
        readonly Button add, comparison, baseline, test, cancel;
        readonly Text pickerTitle;
        readonly RectTransform picker;
        readonly CanvasGroup main;
        readonly Button[] choices = new Button[9];
        readonly Action<Drive424TestKind> testChanged;
        Drive424TestPlan plan, steering, grip;
        Button opener;
        int selected;
        bool choosingTest;
        bool running;

        internal SpecialTestLapPlanView(RectTransform section, RectTransform content, DrivingMenuStyle style, bool isVr,
            Action<Drive424TestKind> testChanged)
        {
            this.testChanged = testChanged;
            main = content.gameObject.AddComponent<CanvasGroup>();
            test = style.Button(content, "Test type", 32, 112, 364, 44, () => OpenPicker(-1));
            for (int i = 0; i < MaximumLaps; i++)
            {
                int row = i;
                lapLabels[i] = style.Label(content, "", 0, 0, 100, 36, 20, Color.white);
                selectors[i] = style.Button(content, $"Lap row {i + 1} model", 0, 0, 260, 36, () => OpenPicker(row));
                modelLabels[i] = selectors[i].GetComponentInChildren<Text>();
                remove[i] = style.Button(content, $"Remove lap row {i + 1}", 0, 0, 100, 36, () =>
                {
                    plan.Remove(row);
                    RefreshRows();
                });
                remove[i].GetComponentInChildren<Text>().text = "Remove";
            }

            add = style.Button(content, "Add lap", 406, 402, 137, 48, () =>
            {
                plan.AddBaseline();
                RefreshRows();
            });
            comparison = style.Button(content, "Load comparison", 32, 402, 208, 48, () =>
            {
                plan.LoadComparison();
                RefreshRows();
            });
            baseline = style.Button(content, "All baseline", 251, 402, 144, 48, () =>
            {
                plan.SetAllBaseline();
                RefreshRows();
            });

            FitText(comparison.GetComponentInChildren<Text>(), 208, 18);
            FitText(baseline.GetComponentInChildren<Text>(), 144, 18);

            picker = DrivingMenuStyle.Rect(section, "Lap model options", 157, 111, 506, 342);
            style.Fill(picker, DrivingMenuStyle.Background, !isVr);
            style.Fill(DrivingMenuStyle.Rect(picker, "Accent", 0, 0, 506, 4), DrivingMenuStyle.Accent);
            pickerTitle = style.Label(picker, "", 22, 14, 462, 38, 23, Color.white, FontStyle.Bold);
            for (int i = 0; i < choices.Length; i++)
            {
                int option = i;
                choices[i] = style.Button(picker, "", 22, 57, 462, 42, () => SelectOption(option));
            }
            cancel = style.Button(picker, "Cancel model selection", 22, 65, 462, 42, ClosePicker);
            cancel.GetComponentInChildren<Text>().text = "Cancel";
            Bind(null, null, Drive424TestKind.Steering);
        }

        internal void Bind(Drive424TestPlan steeringPlan, Drive424TestPlan gripPlan, Drive424TestKind kind)
        {
            steering = steeringPlan ?? steeringPreview;
            grip = gripPlan ?? gripPreview;
            plan = kind == Drive424TestKind.TrackGrip ? grip : steering;
            ClosePicker();
            RefreshRows();
        }

        internal void SetRunning(bool active)
        {
            if (running == active) return;
            running = active;
            ClosePicker();
            RefreshRows();
        }

        void OpenPicker(int row)
        {
            if (running || row >= plan.Count) return;
            selected = row;
            choosingTest = row == -1;
            opener = choosingTest ? test : selectors[row];
            pickerTitle.text = choosingTest ? "Special test" : plan.Kind == Drive424TestKind.TrackGrip
                ? $"Lap {row + 1} grip" : $"Lap {row + 1} model";
            int count = choosingTest ? 2 : plan.OptionCount;
            bool columns = count > 6;
            for (int i = 0; i < choices.Length; i++)
            {
                var choice = choices[i];
                choice.gameObject.SetActive(i < count);
                if (i >= count) continue;
                var rect = (RectTransform)choice.transform;
                rect.anchoredPosition = new Vector2(22 + (columns ? i % 2 * 236 : 0),
                    -(57 + (columns ? i / 2 : i) * 48));
                float width = columns ? 226 : 462;
                rect.sizeDelta = new Vector2(width, 42);
                string label = choosingTest ? Drive424TestPlan.Name((Drive424TestKind)i) : plan.Label(i);
                choice.name = label;
                var text = choice.GetComponentInChildren<Text>();
                text.text = label;
                FitText(text, width, 21);
            }
            int cancelY = 65 + (columns ? (count + 1) / 2 : count) * 48;
            ((RectTransform)cancel.transform).anchoredPosition = new Vector2(22, -cancelY);
            picker.sizeDelta = new Vector2(picker.sizeDelta.x, cancelY + 62);
            main.interactable = false;
            picker.gameObject.SetActive(true);
            int current = choosingTest ? (int)plan.Kind : plan[row];
            EventSystem.current?.SetSelectedGameObject(choices[current].gameObject);
        }

        void SelectOption(int option)
        {
            if (choosingTest)
            {
                plan = option == (int)Drive424TestKind.TrackGrip ? grip : steering;
                testChanged(plan.Kind);
            }
            else plan.Set(selected, option);
            ClosePicker();
            RefreshRows();
        }

        internal bool PickerOpen => picker.gameObject.activeSelf;

        internal void ClosePicker()
        {
            bool wasOpen = picker.gameObject.activeSelf;
            picker.gameObject.SetActive(false);
            main.interactable = true;
            if (wasOpen && opener != null)
                EventSystem.current?.SetSelectedGameObject(opener.gameObject);
            opener = null;
        }

        void RefreshRows()
        {
            bool compact = plan.Count > RowsPerColumn;
            for (int i = 0; i < MaximumLaps; ++i)
            {
                bool visible = i < plan.Count;
                lapLabels[i].gameObject.SetActive(visible);
                selectors[i].gameObject.SetActive(visible);
                remove[i].gameObject.SetActive(visible && plan.Count > 1);
                if (!visible) continue;

                int x = 32 + (i / RowsPerColumn) * 386;
                int y = 163 + i % RowsPerColumn * 39;
                var label = lapLabels[i].rectTransform;
                label.anchoredPosition = new Vector2(x, -y);
                lapLabels[i].text = $"Lap {i + 1}";

                var modelRect = (RectTransform)selectors[i].transform;
                modelRect.anchoredPosition = new Vector2(x + (compact ? 68 : 145), -y);
                float modelWidth = compact ? 228 : 470;
                modelRect.sizeDelta = new Vector2(modelWidth, 36);
                modelLabels[i].text = plan.Label(plan[i]) + "  ▾";
                FitText(modelLabels[i], modelWidth, compact ? 17 : 21);
                selectors[i].interactable = !running;

                var removeRect = (RectTransform)remove[i].transform;
                removeRect.anchoredPosition = new Vector2(x + (compact ? 306 : 629), -y);
                float removeWidth = compact ? 64 : 127;
                removeRect.sizeDelta = new Vector2(removeWidth, 36);
                FitText(remove[i].GetComponentInChildren<Text>(), removeWidth, compact ? 11 : 21);
                remove[i].interactable = !running;
            }

            test.GetComponentInChildren<Text>().text = Drive424TestPlan.Name(plan.Kind) + "  ▾";
            test.interactable = !running;
            add.interactable = !running && plan.Count < MaximumLaps;
            comparison.interactable = baseline.interactable = !running;
        }

        static void FitText(Text text, float width, int fontSize)
        {
            var rect = text.rectTransform;
            float scale = rect.localScale.x;
            rect.sizeDelta = new Vector2((width - 16) / scale, rect.sizeDelta.y);
            text.fontSize = Mathf.RoundToInt(fontSize / scale);
        }
    }
}
