using System;
using Fbx2Vmd.FBXImporter;
using NUnit.Framework;

namespace Tests.Editor.FBXImporter
{
    public sealed class HumanoidPelvisLoweringEnvelopeTests
    {
        private const float Tolerance = 1e-6f;

        [Test]
        public void Given_SingleFrameRelease_When_Building_Then_SpreadsReleaseByMaximumChange()
        {
            // 낮춤 -60mm가 한 프레임에 풀리는 해제 튐(f11120 형태).
            float[] envelope = HumanoidPelvisLoweringEnvelope.Build(
                new[] { -0.06f, -0.06f, 0f, 0f, 0f, 0f, 0f, 0f }, 0.012f);

            CollectionAssert.AreEqual(
                new[] { -0.06f, -0.06f, -0.048f, -0.036f, -0.024f, -0.012f, 0f, 0f },
                envelope, new ToleranceComparer());
        }

        [Test]
        public void Given_SuddenTouchdownDrop_When_Building_Then_LowersBeforehandWithoutExceedingRequest()
        {
            float[] offsets = { 0f, 0f, 0f, -0.03f, -0.03f };
            float[] envelope = HumanoidPelvisLoweringEnvelope.Build(offsets, 0.012f);

            CollectionAssert.AreEqual(new[] { 0f, -0.006f, -0.018f, -0.03f, -0.03f },
                envelope, new ToleranceComparer());
            for (int i = 0; i < offsets.Length; i++)
                Assert.That(envelope[i], Is.LessThanOrEqualTo(offsets[i] + Tolerance));
            for (int i = 1; i < envelope.Length; i++)
                Assert.That(Math.Abs(envelope[i] - envelope[i - 1]), Is.LessThanOrEqualTo(0.012f + Tolerance));
        }

        [Test]
        public void Given_InvalidOrUpwardOffsets_When_Building_Then_TreatsThemAsNoLowering()
        {
            float[] envelope = HumanoidPelvisLoweringEnvelope.Build(
                new[] { float.NaN, 0.05f, float.PositiveInfinity }, 0.012f);

            CollectionAssert.AreEqual(new[] { 0f, 0f, 0f }, envelope);
        }

        [TestCase(0f)]
        [TestCase(-0.01f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void Given_InvalidMaximumChange_When_Building_Then_Throws(float maximumChange)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                HumanoidPelvisLoweringEnvelope.Build(new[] { 0f }, maximumChange));
        }

        [Test]
        public void Given_EmptyOffsets_When_Building_Then_ReturnsEmpty()
        {
            Assert.That(HumanoidPelvisLoweringEnvelope.Build(Array.Empty<float>(), 0.012f), Is.Empty);
        }

        [TestCase(0f, -0.01f)]
        [TestCase(0.5f, -0.015f)]
        [TestCase(1.25f, -0.0225f)]
        [TestCase(2f, -0.03f)]
        [TestCase(-0.5f, -0.01f)]
        [TestCase(2.3f, -0.03f)]
        [TestCase(float.NaN, 0f)]
        public void Given_SubFrame_When_Sampling_Then_InterpolatesAndHoldsEndValues(float frame, float expected)
        {
            // 끝 시간이 마지막 프레임을 조금 넘어도(2.3) 낮춤이 0으로 풀리지 않아야 함.
            float[] envelope = { -0.01f, -0.02f, -0.03f };

            Assert.That(HumanoidPelvisLoweringEnvelope.Sample(envelope, frame), Is.EqualTo(expected).Within(Tolerance));
        }

        private sealed class ToleranceComparer : System.Collections.IComparer
        {
            public int Compare(object x, object y) =>
                Math.Abs((float)x - (float)y) <= Tolerance ? 0 : ((float)x).CompareTo((float)y);
        }
    }
}
