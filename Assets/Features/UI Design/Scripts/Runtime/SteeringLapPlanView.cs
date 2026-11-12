using Perrinn424;
using Perrinn424.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    internal sealed class SteeringLapPlanView
    {
        const int RowsPerPage = 4;
        readonly Drive424SteeringPlan preview = new Drive424SteeringPlan();
        readonly Text[] lapLabels = new Text[RowsPerPage];
        readonly Button[] selectors = new Button[RowsPerPage];
        readonly Text[] modelLabels = new Text[RowsPerPage];
        readonly Button[] remove = new Button[RowsPerPage];
        readonly Button previous, next, add, comparison, baseline;
        readonly Text pageLabel, pickerTitle;
        readonly RectTransform picker;
        readonly CanvasGroup main;
        readonly Button[] choices;
        readonly Drive424SteeringModel[] models;
        Drive424SteeringPlan plan;
        int page, selected;
        bool running;

        internal SteeringLapPlanView(RectTransform section, RectTransform content, DrivingMenuStyle style, bool isVr)
        {
            main = content.gameObject.AddComponent<CanvasGroup>();
            for (int i = 0; i < RowsPerPage; i++)
            {
                int row = i;
                int y = 150 + i * 47;
                lapLabels[i] = style.Label(content, "", 32, y, 145, 42, 21, Color.white);
                selectors[i] = style.Button(content, $"Lap row {i + 1} model", 183, y, 466, 42, () => OpenPicker(row));
                modelLabels[i] = selectors[i].GetComponentInChildren<Text>();
                remove[i] = style.Button(content, $"Remove lap row {i + 1}", 662, y, 126, 42, () =>
                {
                    plan.Remove(page * RowsPerPage + row);
                    page = Mathf.Min(page, (plan.Count - 1) / RowsPerPage);
                    RefreshRows();
                });
                remove[i].GetComponentInChildren<Text>().text = "Remove";
            }

            previous = style.Button(content, "Previous laps", 32, 345, 174, 42, () => ChangePage(-1));
            next = style.Button(content, "Next laps", 362, 345, 138, 42, () => ChangePage(1));
            pageLabel = style.Label(content, "", 214, 345, 140, 42, 19, DrivingMenuStyle.Muted,
                FontStyle.Normal, TextAnchor.MiddleCenter);
            add = style.Button(content, "Add lap", 606, 345, 182, 42, () =>
            {
                plan.AddBaseline();
                page = (plan.Count - 1) / RowsPerPage;
                RefreshRows();
            });
            comparison = style.Button(content, "Load comparison", 32, 402, 223, 48, () =>
            {
                plan.LoadComparison();
                page = 0;
                RefreshRows();
            });
            baseline = style.Button(content, "All baseline", 269, 402, 186, 48, () =>
            {
                plan.SetAllBaseline();
                RefreshRows();
            });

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
            page = 0;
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

        void ChangePage(int delta)
        {
            page += delta;
            RefreshRows();
        }

        void OpenPicker(int row)
        {
            selected = page * RowsPerPage + row;
            if (running || selected <= 0 || selected >= plan.Count) return;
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
            if (wasOpen && selected > 0)
                EventSystem.current?.SetSelectedGameObject(selectors[selected % RowsPerPage].gameObject);
        }

        void RefreshRows()
        {
            for (int i = 0; i < RowsPerPage; i++)
            {
                int index = page * RowsPerPage + i;
                bool visible = index < plan.Count;
                lapLabels[i].gameObject.SetActive(visible);
                selectors[i].gameObject.SetActive(visible);
                remove[i].gameObject.SetActive(visible && index > 0);
                if (!visible) continue;
                lapLabels[i].text = $"Lap {index + 1}";
                string label = Drive424SteeringPlan.Label(plan[index]);
                modelLabels[i].text = index == 0 ? label : label + "  ▾";
                selectors[i].interactable = !running && index > 0;
                remove[i].interactable = !running;
            }

            int first = page * RowsPerPage + 1;
            int last = Mathf.Min(first + RowsPerPage - 1, plan.Count);
            pageLabel.text = $"{first}–{last} of {plan.Count}";
            previous.interactable = page > 0;
            next.interactable = last < plan.Count;
            add.interactable = !running && plan.Count < Drive424SteeringPlan.MaximumLaps;
            comparison.interactable = baseline.interactable = !running;
        }
    }
}
