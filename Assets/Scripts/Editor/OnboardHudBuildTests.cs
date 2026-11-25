using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Perrinn424.EditorTools
{
    public class OnboardHudBuildTests
    {
        [Test]
        public void CarHudValidationAcceptsTheRuntimeBuildRows()
        {
            var car = PrefabUtility.LoadPrefabContents(Perrinn424HudSetup.CarPath);
            try
            {
                OnboardHudBuild.Apply(car.GetComponentInChildren<OnboardHudDisplay>(true), 42);
                Assert.DoesNotThrow(() => Perrinn424HudSetup.Check(car));
            }
            finally { PrefabUtility.UnloadPrefabContents(car); }
        }

        [TestCase(0, "—")]
        [TestCase(1, "001")]
        [TestCase(42, "042")]
        [TestCase(999, "999")]
        [TestCase(1000, "1000")]
        [TestCase(999999, "999999")]
        [TestCase(1000000, "—")]
        public void ReleaseNumbersHaveAtLeastThreeDigits(int value, string expected)
        {
            Assert.That(OnboardHudBuild.Format(value), Is.EqualTo(expected));
        }

        [TestCase("42", 42)]
        [TestCase("0042", 42)]
        [TestCase("-1", 0)]
        [TestCase("0", 0)]
        [TestCase("1000000", 0)]
        [TestCase("1.5", 0)]
        [TestCase("latest", 0)]
        public void NativeHandoffRejectsInvalidOrUnknownNumbers(string argument, int expected)
        {
            Assert.That(OnboardHudBuild.ReadNumber(new[] { "player", "-drive424BuildNumber", argument }), Is.EqualTo(expected));
            Assert.That(OnboardHudBuild.ReadNumber(new[] { "player", "-drive424BuildNumber" }), Is.Zero);
            Assert.That(OnboardHudBuild.ReadNumber(new[] { "player" }), Is.Zero);
        }

        [Test]
        public void PublishedHudGetsThreeRowsWithoutDuplicatesOrLosingTheRearView()
        {
            var root = PrefabUtility.LoadPrefabContents(Perrinn424HudSetup.DisplayPath);
            try
            {
                var hud = root.GetComponentInChildren<OnboardHudDisplay>(true);
                var rearView = hud.rearView.rectTransform;
                var position = rearView.anchoredPosition;
                var size = rearView.sizeDelta;
                var texture = hud.rearView.texture;
                OnboardHudBuild.Apply(hud, 42);
                OnboardHudBuild.Apply(hud, 1000);
                var values = new[] { hud.transform.Find("Build Value").GetComponent<Text>(), hud.framesPerSecond, hud.referenceLap };
                var leftValues = new[] { hud.throttle, hud.brake, hud.batteryTemperature };
                Assert.That(values[0].text, Is.EqualTo("1000"));
                Assert.That(hud.GetComponentsInChildren<Text>(true).Count(text => text.name == "Build Value"), Is.EqualTo(1));
                Assert.That(hud.idealLap.gameObject.activeSelf, Is.False);
                Assert.That(hud.transform.Find("Current Label").gameObject.activeSelf, Is.False);
                Assert.That(hud.recordedDate.gameObject.activeSelf, Is.False);
                Assert.That(hud.transform.Find("Recorded Date Label").gameObject.activeSelf, Is.False);
                for (int i = 0; i < values.Length; i++)
                {
                    var rect = values[i].rectTransform;
                    Assert.That(rect.anchoredPosition.y, Is.EqualTo(leftValues[i].rectTransform.anchoredPosition.y));
                    var label = hud.transform.Find(values[i].name.Replace(" Value", " Label")).GetComponent<Text>();
                    Assert.That(label.rectTransform.anchoredPosition.y, Is.EqualTo(leftValues[i].rectTransform.anchoredPosition.y));
                    Assert.That(label.alignment, Is.EqualTo(TextAnchor.MiddleLeft));
                    Assert.That(values[i].alignment, Is.EqualTo(TextAnchor.MiddleRight));
                    Assert.That(-rect.anchoredPosition.y + rect.sizeDelta.y, Is.LessThanOrEqualTo(256));
                    Assert.That(values[i].fontSize, Is.EqualTo(36));
                    Assert.That(values[i].raycastTarget, Is.False);
                }
                OnboardHudBuild.Apply(hud, 999999);
                Assert.That(values[0].preferredWidth, Is.LessThanOrEqualTo(values[0].rectTransform.rect.width));
                Assert.That(rearView.anchoredPosition, Is.EqualTo(position));
                Assert.That(rearView.sizeDelta, Is.EqualTo(size));
                Assert.That(hud.rearView.texture, Is.SameAs(texture));
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
