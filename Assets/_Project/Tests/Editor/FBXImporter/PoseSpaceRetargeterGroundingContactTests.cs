using FbxMotion.Retargeting;
using NUnit.Framework;

namespace Tests.Editor.FBXImporter
{
    public class PoseSpaceRetargeterGroundingContactTests
    {
        [Test]
        public void Given_NoRendererBounds_When_ResolvingGroundingContact_Then_UsesFootBottom()
        {
            float contactBottomY = ResolveGroundingContactBottomY(
                lowestFootBottomY: 0.12f,
                hasRendererBounds: false,
                rendererMinY: -0.4f,
                rejectRendererGroundingOutliers: true,
                maxRendererFootGroundingSeparation: 0.08f,
                out bool rendererGroundingOutlier);

            Assert.That(contactBottomY, Is.EqualTo(0.12f).Within(0.0001f));
            Assert.That(rendererGroundingOutlier, Is.False);
        }

        [Test]
        public void Given_OutlierRejectionDisabled_When_ResolvingGroundingContact_Then_UsesRendererBounds()
        {
            float contactBottomY = ResolveGroundingContactBottomY(
                lowestFootBottomY: 0.12f,
                hasRendererBounds: true,
                rendererMinY: -0.4f,
                rejectRendererGroundingOutliers: false,
                maxRendererFootGroundingSeparation: 0.08f,
                out bool rendererGroundingOutlier);

            Assert.That(contactBottomY, Is.EqualTo(-0.4f).Within(0.0001f));
            Assert.That(rendererGroundingOutlier, Is.False);
        }

        [Test]
        public void Given_RendererWithinSeparationLimit_When_ResolvingGroundingContact_Then_UsesRendererBounds()
        {
            float contactBottomY = ResolveGroundingContactBottomY(
                lowestFootBottomY: 0.12f,
                hasRendererBounds: true,
                rendererMinY: 0.07f,
                rejectRendererGroundingOutliers: true,
                maxRendererFootGroundingSeparation: 0.08f,
                out bool rendererGroundingOutlier);

            Assert.That(contactBottomY, Is.EqualTo(0.07f).Within(0.0001f));
            Assert.That(rendererGroundingOutlier, Is.False);
        }

        [Test]
        public void Given_RendererOutsideSeparationLimit_When_ResolvingGroundingContact_Then_UsesFootBottomAndReportsOutlier()
        {
            float contactBottomY = ResolveGroundingContactBottomY(
                lowestFootBottomY: 0.12f,
                hasRendererBounds: true,
                rendererMinY: -0.4f,
                rejectRendererGroundingOutliers: true,
                maxRendererFootGroundingSeparation: 0.08f,
                out bool rendererGroundingOutlier);

            Assert.That(contactBottomY, Is.EqualTo(0.12f).Within(0.0001f));
            Assert.That(rendererGroundingOutlier, Is.True);
        }

        [Test]
        public void Given_EstimatedFootRadiusAndRendererWithinLimit_When_ResolvingPrimaryGroundingContact_Then_UsesRendererBounds()
        {
            float contactBottomY = ResolveGroundingContactBottomY(
                lowestFootBottomY: 0.064f,
                hasRendererBounds: true,
                rendererMinY: -0.009f,
                rejectRendererGroundingOutliers: true,
                maxRendererFootGroundingSeparation: 0.12f,
                out bool rendererGroundingOutlier);

            Assert.That(contactBottomY, Is.EqualTo(-0.009f).Within(0.0001f), "A calibrated foot radius must not make primary grounding ignore the visible renderer floor contact.");
            Assert.That(rendererGroundingOutlier, Is.False);
        }

        private static float ResolveGroundingContactBottomY(
            float lowestFootBottomY,
            bool hasRendererBounds,
            float rendererMinY,
            bool rejectRendererGroundingOutliers,
            float maxRendererFootGroundingSeparation,
            out bool rendererGroundingOutlier)
        {
            return GroundingStabilizer.ResolveGroundingContactBottomY(
                lowestFootBottomY,
                hasRendererBounds,
                rendererMinY,
                rejectRendererGroundingOutliers,
                maxRendererFootGroundingSeparation,
                out rendererGroundingOutlier);
        }

    }
}
