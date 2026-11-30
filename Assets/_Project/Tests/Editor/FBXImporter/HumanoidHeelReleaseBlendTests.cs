using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidHeelReleaseBlendTests
    {
        [Test]
        public void Given_HeelWeightFadingToZero_When_ResolvingToeClampWeight_Then_ChangesContinuously()
        {
            // 앞꿈치 지지를 유지한 채 뒤꿈치 가중치가 0에 다가갈 때와 0일 때의 발끝 상한 세기가 같아야 함(f7565 무릎 튐 회귀).
            float nearZero = HumanoidSupportBlendWeights.ResolveToeClampWeight(new Vector2(0.001f, 1f));
            float atZero = HumanoidSupportBlendWeights.ResolveToeClampWeight(new Vector2(0f, 1f));
            Assert.That(atZero - nearZero, Is.LessThan(0.01f));
            Assert.That(atZero, Is.EqualTo(1f));
            Assert.That(HumanoidSupportBlendWeights.ResolveToeClampWeight(new Vector2(1f, 1f)), Is.EqualTo(0f),
                "뒤꿈치가 완전히 지지 중이면 앞꿈치 단독 발끝 상한은 쓰지 않음");
            Assert.That(HumanoidSupportBlendWeights.ResolveToeClampWeight(new Vector2(0.5f, 1f)), Is.EqualTo(0.5f));
        }

        [Test]
        public void Given_SupportWeightFadingToZero_When_BlendingSurfaceWeight_Then_ReachesFallbackWithoutJump()
        {
            const float fallback = 0.8f;
            float nearZero = HumanoidSupportBlendWeights.BlendSurfaceWeight(0.001f, fallback);
            Assert.That(nearZero - HumanoidSupportBlendWeights.BlendSurfaceWeight(0f, fallback), Is.LessThan(0.01f));
            Assert.That(HumanoidSupportBlendWeights.BlendSurfaceWeight(0f, fallback), Is.EqualTo(fallback));
            Assert.That(HumanoidSupportBlendWeights.BlendSurfaceWeight(1f, fallback), Is.EqualTo(1f));
            Assert.That(HumanoidSupportBlendWeights.BlendSurfaceWeight(0.4f, 0f), Is.EqualTo(0.4f).Within(1e-6f),
                "보조 가중치가 없으면 기존 지지 가중치를 그대로 씀");
        }

        [Test]
        public void Given_WeightGrid_When_Blending_Then_StaysWithinSupportAndOne()
        {
            for (int i = 0; i <= 10; i++)
            for (int j = 0; j <= 10; j++)
            {
                float primary = i / 10f, fallback = j / 10f;
                float blended = HumanoidSupportBlendWeights.BlendSurfaceWeight(primary, fallback);
                Assert.That(blended, Is.InRange(primary, 1f), $"지지 {primary} 보조 {fallback}");
                Assert.That(blended, Is.InRange(fallback, 1f), $"지지 {primary} 보조 {fallback}");
                float toe = HumanoidSupportBlendWeights.ResolveToeClampWeight(new Vector2(primary, fallback));
                Assert.That(toe, Is.InRange(0f, fallback), "발끝 상한 세기는 앞꿈치 가중치를 넘지 않음");
            }
        }
    }
}
