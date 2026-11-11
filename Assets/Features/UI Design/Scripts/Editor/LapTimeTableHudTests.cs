using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.TestTools;
using VehiclePhysics.Timing;

namespace Perrinn424.UI.Editor
{
    public class LapTimeTableHudTests
    {
        private const string Content = "Assets/Features/UI Design/Content/";

        [UnityTest]
        public IEnumerator LapAndIdealRowsFitTrackSectors()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            yield return new EnterPlayMode();
            yield return CheckTimingTable("Time Table.prefab", 1);
            yield return CheckTimingTable("Time Table.prefab", 3);
            yield return CheckTimingTable("Time Table.prefab", 5);
            yield return CheckTimingTable("Time Table 3 sectors.prefab", 3);
            yield return CheckTimingTable("Time Table 3 sectors.prefab", 7);
            yield return new ExitPlayMode();
        }

        private static IEnumerator CheckTimingTable(string prefabName, int sectors)
        {
            var timerObject = new GameObject("Track timer");
            timerObject.SetActive(false);
            var timer = timerObject.AddComponent<LapTimer>();
            timer.sectors = sectors;
            timer.showGUI = false;
            timerObject.SetActive(true);

            var canvas = new GameObject("Timing HUD", typeof(Canvas));
            canvas.SetActive(false);
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Content + prefabName);
                var instance = Object.Instantiate(prefab, canvas.transform, false);
                var table = instance.GetComponent<LapTimeTable>();
                var listener = instance.AddComponent<LapTimerListener>();
                var binding = new SerializedObject(listener);
                binding.FindProperty("lapTimeTable").objectReferenceValue = table;
                binding.ApplyModifiedPropertiesWithoutUndo();
                canvas.SetActive(true);
                Canvas.ForceUpdateCanvases();
                yield return null;
                Canvas.ForceUpdateCanvases();

                var idealRow = (LapRow)new SerializedObject(table).FindProperty("idealLapRow").objectReferenceValue;
                Assert.That(idealRow.gameObject.activeInHierarchy, Is.True);
                var idealCells = VisibleCells(idealRow);
                Assert.That(idealCells.Length, Is.EqualTo(sectors + 2));
                Assert.That(idealCells.Skip(1).Select(TextOf), Is.All.Empty);

                table.UpdateRollingTime(12.5f, 72.5f);
                var lapRow = instance.GetComponentsInChildren<LapRow>().Single(row => row != idealRow);
                var lapCells = VisibleCells(lapRow);
                Assert.That(lapCells.Length, Is.EqualTo(sectors + 2));
                Assert.That(TextOf(lapCells[1]), Is.EqualTo(lapCells[1].timeFormatter.ToString(12.5f)));
                Assert.That(TextOf(lapCells.Last()), Is.EqualTo("1:12.500"));
                Assert.That(lapCells.Skip(2).Take(sectors - 1).Select(TextOf), Is.All.Empty);

                var content = (RectTransform)new SerializedObject(table).FindProperty("rowParent").objectReferenceValue;
                Canvas.ForceUpdateCanvases();
                Assert.That(content.rect.width, Is.GreaterThan(0f));
                Assert.That(CellRightEdge(lapCells.Last()), Is.LessThanOrEqualTo(content.rect.width + 0.01f));
                for (int i = 0; i < lapCells.Length; i++)
                    Assert.That(CellRightEdge(lapCells[i]), Is.EqualTo(CellRightEdge(idealCells[i])).Within(0.01f),
                        $"{prefabName}, {sectors} sectors, column {i}");

                for (int i = 1; i < sectors; i++)
                {
                    timer.onSector.Invoke(i, 60f);
                    Assert.That(TextOf(idealCells[i]), Is.EqualTo(idealCells[i].timeFormatter.ToString(60f)));
                    Assert.That(TextOf(idealCells.Last()), Is.Empty);
                }

                timer.onSector.Invoke(sectors, 60f);
                Assert.That(table.timeTable.LapCount, Is.EqualTo(1));
                Assert.That(table.timeTable[0].IsCompleted, Is.True);
                Assert.That(TextOf(lapCells.Last()), Is.EqualTo($"{sectors}:00.000"));
                Assert.That(TextOf(idealCells.Last()), Is.EqualTo(TextOf(lapCells.Last())));
            }
            finally
            {
                canvas.SetActive(false);
                timerObject.SetActive(false);
                Object.Destroy(canvas);
                Object.Destroy(timerObject);
            }
        }

        private static TimeCell[] VisibleCells(LapRow row) => row.GetComponentsInChildren<TimeCell>();
        private static string TextOf(TimeCell cell) => cell.GetComponentInChildren<Text>().text;

        private static float CellRightEdge(TimeCell cell)
        {
            var rect = (RectTransform)cell.transform;
            return rect.localPosition.x + rect.rect.xMax;
        }
    }
}
