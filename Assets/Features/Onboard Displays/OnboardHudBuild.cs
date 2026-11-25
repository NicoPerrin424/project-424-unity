using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace Perrinn424
{
    /// <summary>The installed release identity, fitted to both existing and newly built HUD content.</summary>
    public static class OnboardHudBuild
    {
        public static int ReadNumber(string[] arguments)
        {
            for (int i = 0; i + 1 < arguments.Length; i++)
                if (arguments[i] == "-drive424BuildNumber")
                    return int.TryParse(arguments[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int value)
                        && value > 0 && value <= 999999 ? value : 0;
            return 0;
        }

        public static string Format(int number)
        {
            return number > 0 && number <= 999999 ? number.ToString("D3", CultureInfo.InvariantCulture) : "—";
        }

        public static void Apply(OnboardHudDisplay hud, int number)
        {
            var display = hud.transform;
            var fpsLabel = display.Find("FPS Label");
            if (!fpsLabel || !hud.framesPerSecond) return;
            var buildLabel = TextAt(display, "Build Label", fpsLabel.GetComponent<Text>());
            var buildValue = TextAt(display, "Build Value", hud.framesPerSecond);
            buildLabel.text = "BUILD";
            buildValue.text = Format(number);
            var labels = new[] { buildLabel, fpsLabel.GetComponent<Text>(), display.Find("Reference Lap Label").GetComponent<Text>() };
            var values = new[] { buildValue, hud.framesPerSecond, hud.referenceLap };
            var leftValues = new[] { hud.throttle, hud.brake, hud.batteryTemperature };
            for (int i = 0; i < values.Length; i++)
                foreach (var text in new[] { labels[i], values[i] })
                {
                    var rect = text.rectTransform;
                    float y = leftValues[i] ? leftValues[i].rectTransform.anchoredPosition.y : -(38 + i * 60);
                    rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, y);
                    rect.sizeDelta = new Vector2(rect.sizeDelta.x, 60);
                    text.raycastTarget = false;
                }
            // Keep the old serialized binding compatible with already published content.
            if (hud.idealLap) hud.idealLap.gameObject.SetActive(false);
            var currentLabel = display.Find("Current Label");
            if (currentLabel) currentLabel.gameObject.SetActive(false);
            if (hud.recordedDate) hud.recordedDate.gameObject.SetActive(false);
            var recordedLabel = display.Find("Recorded Date Label");
            if (recordedLabel) recordedLabel.gameObject.SetActive(false);
        }

        static Text TextAt(Transform parent, string name, Text original)
        {
            var existing = parent.Find(name);
            if (existing) return existing.GetComponent<Text>();
            var text = Object.Instantiate(original, parent);
            text.name = name;
            return text;
        }
    }
}
