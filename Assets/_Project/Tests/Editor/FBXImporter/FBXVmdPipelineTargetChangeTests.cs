using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class FBXVmdPipelineTargetChangeTests
    {
        private GameObject _first, _second;

        [SetUp]
        public void SetUp()
        {
            _first = new GameObject("first");
            _second = new GameObject("second");
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_first);
            Object.DestroyImmediate(_second);
        }

        [Test]
        public void Given_PreparedMotion_When_TargetChanges_Then_MotionIsReleased()
        {
            Assert.IsTrue(FBXVmdPipeline.ShouldReleaseMotionOnTargetChange(_first, _second, true));
            Assert.IsTrue(FBXVmdPipeline.ShouldReleaseMotionOnTargetChange(_first, null, true));
        }

        [Test]
        public void Given_DestroyedTarget_When_TargetCleared_Then_MotionIsReleased()
        {
            var destroyed = new GameObject("destroyed");
            Object.DestroyImmediate(destroyed);

            Assert.IsTrue(FBXVmdPipeline.ShouldReleaseMotionOnTargetChange(destroyed, null, true));
        }

        [Test]
        public void Given_SameTargetOrNoMotion_When_TargetAssigned_Then_MotionIsKept()
        {
            Assert.IsFalse(FBXVmdPipeline.ShouldReleaseMotionOnTargetChange(_first, _first, true));
            Assert.IsFalse(FBXVmdPipeline.ShouldReleaseMotionOnTargetChange(_first, _second, false));
        }
    }
}
