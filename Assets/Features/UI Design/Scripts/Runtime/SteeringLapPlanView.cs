using Perrinn424;
using Perrinn424.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    internal sealed class SteeringLapPlanView
    {
        const int RowsPerColumn = 6;
        const int MaximumLaps = Drive424SteeringPlan.MaximumLaps;
        readonly Drive424SteeringPlan preview = new Drive424SteeringPlan();
        readonly Text[] lapLabels = new Text[MaximumLaps];
        readonly Button[] selectors = new Button[MaximumLaps];
        readonly Text[] modelLabels = new Text[MaximumLaps];
        readonly Button[] remove = new Button[MaximumLaps];
        readonly Button add, comparison, baseline;
        readonly Text pickerTitle;
        readonly RectTransform picker;
        readonly CanvasGroup main;
        readonly Button[] choices;
        readonly Drive424SteeringModel[] models;
        Drive424SteeringPlan plan;
        int selected;
        bool running;

        internal SteeringLapPlanView(RectTransform section, RectTransform content, DrivingMenuStyle style, bool isVr)
        {
            main = content.gameObject.AddComponent<CanvasGroup>();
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
            models = (Drive424SteeringModel[])System.Enum.GetValues(typeof(Drive424SteeringModel));
            choices = new Button[models.Length];
            for (int i = 0; i < models.Length; ++i)
            {
                var model = models[i];
                choices[i] = style.Button(picker, Drive424SteeringPlan.Label(model), 22, 57 + i * 48, 462, 42, () =>
                {
                    plan.Set(selected, model);
                    ClosePicker();
                    RefreshRows();
                });
            }
            int cancelY = 65 + models.Length * 48;
            picker.sizeDelta = new Vector2(picker.sizeDelta.x, cancelY + 62);
            style.Button(picker, "Cancel model selection", 22, cancelY, 462, 42, ClosePicker)
                .GetComponentInChildren<Text>().text = "Cancel";
            Bind(null);
        }

        internal void Bind(Drive424SteeringPlan selectedPlan)
        {
            plan = selectedPlan ?? preview;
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
            selected = row;
            if (running || selected < 0 || selected >= plan.Count) return;
            pickerTitle.text = $"Lap {selected + 1} model";
            main.interactable = false;
            picker.gameObject.SetActive(true);
            EventSystem.current?.SetSelectedGameObject(choices[System.Array.IndexOf(models, plan[selected])].gameObject);
        }

        void ClosePicker()
        {
            bool wasOpen = picker.gameObject.activeSelf;
            picker.gameObject.SetActive(false);
            main.interactable = true;
            if (wasOpen)
                EventSystem.current?.SetSelectedGameObject(selectors[selected].gameObject);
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
                int y = 149 + i % RowsPerColumn * 39;
                var label = lapLabels[i].rectTransform;
                label.anchoredPosition = new Vector2(x, -y);
                lapLabels[i].text = $"Lap {i + 1}";

                var modelRect = (RectTransform)selectors[i].transform;
                modelRect.anchoredPosition = new Vector2(x + (compact ? 68 : 145), -y);
                float modelWidth = compact ? 228 : 470;
                modelRect.sizeDelta = new Vector2(modelWidth, 36);
                modelLabels[i].text = Drive424SteeringPlan.Label(plan[i]) + "  ▾";
                FitText(modelLabels[i], modelWidth, compact ? 17 : 21);
                selectors[i].interactable = !running;

                var removeRect = (RectTransform)remove[i].transform;
                removeRect.anchoredPosition = new Vector2(x + (compact ? 306 : 629), -y);
                float removeWidth = compact ? 64 : 127;
                removeRect.sizeDelta = new Vector2(removeWidth, 36);
                FitText(remove[i].GetComponentInChildren<Text>(), removeWidth, compact ? 11 : 21);
                remove[i].interactable = !running;
            }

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
