using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using VehiclePhysics.Timing;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424.EditorTools
{
    public sealed class Drive424RaceGridPlacementTests
    {
        [TestCase("Silverstone", "PH_TRACK_")]
        [TestCase("Le Mans", "01ASPH037")]
        [TestCase("Nordschleife", "ROAD_PHYSICS_MAIN17")]
        public void TenPlacesUseSilverstoneSpacingAndRemainOnTheRacingSurface(string circuit, string roadPrefix)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 " + circuit + " Scene.unity");
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            Physics.SyncTransforms();
            var positions = new Vector3[10];
            var rotations = new Quaternion[10];
            for (int i = 0; i < 10; i++) {
                Assert.That(Drive424RaceGrid.TryPose(car, i + 1, out positions[i], out rotations[i]), Is.True);
                var right = rotations[i] * Vector3.right;
                var forward = rotations[i] * Vector3.forward;
                // Check the footprint corners, not just one supported root point.
                foreach (float side in new[] { -1f, 1f })
                    foreach (float end in new[] { -2.5f, 2.5f }) {
                        var point = positions[i] + right * side + forward * end;
                        Assert.That(Physics.Raycast(point + Vector3.up * 2, Vector3.down, out var hit, 4,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), Is.True);
                        Assert.That(hit.collider.name, Does.StartWith(roadPrefix), circuit + " P" + (i + 1));
                    }
                if (i == 0) continue;
                var delta = Quaternion.Inverse(rotations[0]) * (positions[i] - positions[i - 1]);
                Assert.That(Mathf.Abs(delta.x), Is.EqualTo(6.8f).Within(.01f));
                Assert.That(delta.z, Is.EqualTo(-8).Within(.01f));
                Assert.That(Quaternion.Angle(rotations[0], rotations[i]), Is.LessThan(.01f));
            }
            Assert.That(Drive424RaceGrid.TryPose(car, 0, out _, out _), Is.False);
            Assert.That(Drive424RaceGrid.TryPose(car, 11, out _, out _), Is.False);
        }

        [TestCase("Silverstone", .65f)]
        [TestCase("Le Mans", 5.5f)]
        public void StraightGridsUseTheReviewedCentreAndStartBehindTheDetectionFace(string circuit, float centre)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 " + circuit + " Scene.unity");
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            Physics.SyncTransforms();
            LapSectorMark start = null;
            foreach (var mark in Object.FindObjectsOfType<LapSectorMark>())
                if (mark.sector == 0 && mark.gameObject.scene == car.gameObject.scene) start = mark;
            Assert.That(start, Is.Not.Null);
            var box = start.GetComponent<BoxCollider>();
            var plane = start.transform.TransformPoint(box.center - Vector3.forward * box.size.z * .5f);
            Assert.That(Drive424RaceGrid.TryPose(car, 1, out var position, out var rotation), Is.True);
            var local = Quaternion.Inverse(rotation) * (position - plane);
            Assert.That(local.z, Is.EqualTo(-8).Within(.01f));
            Assert.That(local.x + 3.4f, Is.EqualTo(centre).Within(.01f));
        }

        [Test]
        public void NordschleifeGridIsOnTheLongStraightInsteadOfTheFinishJunction()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity");
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            Physics.SyncTransforms();
            Assert.That(Drive424RaceGrid.TryPose(car, 1, out var position, out var rotation), Is.True);
            Assert.That(position.x, Is.InRange(-560, -550));
            Assert.That(position.z, Is.InRange(1505, 1515));
            Assert.That(Quaternion.Angle(rotation, Quaternion.Euler(0, 59.4f, 0)), Is.LessThan(.01f));
        }
    }
}
