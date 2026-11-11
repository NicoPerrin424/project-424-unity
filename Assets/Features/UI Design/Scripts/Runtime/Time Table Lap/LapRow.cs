using System.Collections.Generic;
using Perrinn424.Utilities;
using UnityEngine;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    public class LapRow : MonoBehaviour
    {
        [SerializeField]
        private TimeCell[] timeCells;

        private List<TimeCell> sectorCells;
        private int sectorCount;
        private float sectorWidth;
        private int sectorFontSize;
        private TimeCell TotalCell => timeCells[timeCells.Length - 1];

        public void SetSectorCount(int count)
        {
            if (sectorCells == null)
            {
                // Existing row prefabs provide a title, one or more sectors, and a separately formatted total.
                sectorCells = new List<TimeCell>();
                for (int i = 1; i < timeCells.Length - 1; i++)
                    sectorCells.Add(timeCells[i]);
                sectorWidth = ((RectTransform)sectorCells[0].transform).rect.width;
                sectorFontSize = sectorCells[0].FontSize;
            }

            sectorCount = count;
            while (sectorCells.Count < count)
            {
                var cell = Instantiate(sectorCells[0], transform);
                cell.transform.SetSiblingIndex(TotalCell.transform.GetSiblingIndex());
                sectorCells.Add(cell);
            }

            for (int i = 0; i < sectorCells.Count; i++)
                sectorCells[i].gameObject.SetActive(i < count);
        }

        public void FitColumns(float availableWidth)
        {
            if (sectorCells == null || availableWidth <= 0f)
                return;

            var layout = GetComponent<HorizontalLayoutGroup>();
            float fixedWidth = ((RectTransform)timeCells[0].transform).rect.width
                + ((RectTransform)TotalCell.transform).rect.width + layout.padding.horizontal
                + layout.spacing * (sectorCount + 1);
            float width = Mathf.Clamp((availableWidth - fixedWidth) / sectorCount, 1f, sectorWidth);
            int fontSize = Mathf.Max(1, Mathf.FloorToInt(sectorFontSize * width / sectorWidth));
            for (int i = 0; i < sectorCount; i++)
                sectorCells[i].SetWidth(width, fontSize);
            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)transform);
        }

        private void Reset()
        {
            timeCells = this.GetComponentsInChildren<TimeCell>();
        }

        public void Refresh(string title, FormatCell titleFormat, LapTime lap, FormatCell cellFormat)
        {
            timeCells[0].SetText(title);
            timeCells[0].ApplyFormat(titleFormat);

            for (int i = 0; i < lap.TimesCount; i++)
            {
                Refresh(i, lap[i], cellFormat);
            }
        }

        public void Refresh(int cellIndex, float time, FormatCell format)
        {
            var cell = CellForTime(cellIndex);
            cell.SetTime(time);
            cell.ApplyFormat(format);
        }

        public void ApplyFormat(int cellIndex, FormatCell format)
        {
            CellForTime(cellIndex).ApplyFormat(format);
        }

        private TimeCell CellForTime(int index) => index == sectorCount ? TotalCell : sectorCells[index];
    } 
}
