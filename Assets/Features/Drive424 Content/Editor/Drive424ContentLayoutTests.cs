using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Perrinn.Drive424.EditorTools
{
    public class Drive424ContentLayoutTests
    {
        Drive424ContentLayout copy;
        [SetUp] public void SetUp()
        {
            copy = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<Drive424ContentLayout>(Drive424ContentLayoutEditor.AssetPath));
        }
        [TearDown] public void TearDown() { UnityEngine.Object.DestroyImmediate(copy); }
        [Test] public void CanonicalLayoutAssignsAllGraphicsWithoutCrossTrackReferences()
        {
            var assigned = Drive424ContentLayoutEditor.Validate(copy);
            Assert.That(assigned.Count, Is.GreaterThan(100));
            Assert.That(assigned.Values.Distinct().Count(), Is.EqualTo(4));
            Assert.That(copy.groups.All(group => group.assets.Length > 0), Is.True);
        }
        [Test] public void MissingGraphicsCannotSilentlyFallBackIntoTheCombinedSceneBundle()
        {
            copy.groups[0].assets = copy.groups[0].assets.Skip(1).ToArray();
            Assert.Throws<InvalidOperationException>(() => Drive424ContentLayoutEditor.Validate(copy));
        }
        [Test] public void DuplicateOrWrongOwnershipFailsValidation()
        {
            var first = copy.groups[0].assets[0];
            copy.groups[0].assets = copy.groups[0].assets.Concat(new[] { first }).ToArray();
            Assert.Throws<InvalidOperationException>(() => Drive424ContentLayoutEditor.Validate(copy));
            copy.groups[0].assets = copy.groups[0].assets.Take(copy.groups[0].assets.Length - 1).ToArray();
            copy.groups[1].assets[0] = first;
            Assert.Throws<InvalidOperationException>(() => Drive424ContentLayoutEditor.Validate(copy));
        }
        [Test] public void OtherScenesAndUnrelatedAssetsCannotBeIncluded()
        {
            copy.scene = null;
            Assert.Throws<InvalidOperationException>(() => Drive424ContentLayoutEditor.Validate(copy));
            copy.scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(Drive424ContentLayoutEditor.ScenePath);
            copy.groups[0].assets[0] = copy;
            Assert.Throws<InvalidOperationException>(() => Drive424ContentLayoutEditor.Validate(copy));
        }
    }
}
