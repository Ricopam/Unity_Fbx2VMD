using System.Collections.Generic;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidShoeFlexTests
    {
        private const string ModelPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";

        [Test]
        public void Given_NarrowBand_When_Measuring_Then_DoesNotRewrite()
        {
            List<float> progress = BuildSamples(0.70f, 0.80f, out List<float> shares);
            HumanoidShoeFlexProfile.Band band = HumanoidShoeFlexProfile.MeasureBand(progress, shares);

            Assert.That(band.IsValid, Is.True);
            Assert.That(HumanoidShoeFlexProfile.NeedsRewrite(band), Is.False);
        }

        [Test]
        public void Given_WideBand_When_Measuring_Then_RewritesAroundOriginalCenter()
        {
            List<float> progress = BuildSamples(0.60f, 0.90f, out List<float> shares);

            Assert.That(HumanoidShoeFlexProfile.NeedsRewrite(HumanoidShoeFlexProfile.MeasureBand(progress, shares)), Is.True);
            Assert.That(HumanoidShoeFlexProfile.MeasureCenter(progress, shares), Is.EqualTo(0.75f).Within(0.02f));
        }

        [Test]
        public void Given_RigidOrHeelContaminatedOrSparseShoe_When_Measuring_Then_IsInvalid()
        {
            var rigid = new List<float>(); var zeros = new List<float>();
            for (int i = 0; i < 200; i++) { rigid.Add(i / 199f); zeros.Add(0f); }
            List<float> heel = BuildSamples(0.60f, 0.90f, out List<float> heelShares);
            for (int i = 0; i < heel.Count; i++) if (heel[i] < 0.1f) heelShares[i] = 0.8f;

            Assert.That(HumanoidShoeFlexProfile.MeasureBand(rigid, zeros).IsValid, Is.False);
            Assert.That(HumanoidShoeFlexProfile.MeasureBand(heel, heelShares).IsValid, Is.False);
            Assert.That(HumanoidShoeFlexProfile.MeasureBand(new List<float> { 0f, 1f }, new List<float> { 0f, 1f }).IsValid, Is.False);
        }

        [Test]
        public void Given_SoleAndTop_When_ResolvingShare_Then_SoleFoldsInNarrowerBand()
        {
            const float center = 0.76f;
            // 중심에서 띠 폭 절반 거리: 밑창(0.05)은 이미 발가락 100%, 발등(0.20)은 아직 섞임.
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center + 0.06f, 0f, center), Is.EqualTo(1f));
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center + 0.06f, 1f, center), Is.InRange(0.6f, 0.99f));
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center, 0.5f, center), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center - 0.30f, 1f, center), Is.EqualTo(0f));
        }

        [Test]
        public void Given_PureFootOutsideBand_When_Checking_Then_IsNotRewritten()
        {
            Assert.That(HumanoidShoeFlexProfile.ShouldRewrite(0f, 0.30f, 0.76f), Is.False);
            Assert.That(HumanoidShoeFlexProfile.ShouldRewrite(0f, 0.70f, 0.76f), Is.True);
            Assert.That(HumanoidShoeFlexProfile.ShouldRewrite(0.5f, 0.95f, 0.76f), Is.True);
        }

        [Test]
        public void Given_YybModel_When_Applying_Then_RewritesCopyOnlyAndRestores()
        {
            GameObject instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath));
            instance.hideFlags = HideFlags.HideAndDontSave;
            var weights = new HumanoidShoeFlexWeights();
            try
            {
                Animator animator = instance.GetComponentInChildren<Animator>(true);
                Transform foot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                SkinnedMeshRenderer renderer = FindFootRenderer(instance, animator.GetBoneTransform(HumanBodyBones.RightToes));
                Mesh original = renderer.sharedMesh;
                BoneWeight1[] originalWeights = original.GetAllBoneWeights().ToArray();
                byte[] originalCounts = original.GetBonesPerVertex().ToArray();

                weights.Apply(animator);
                Mesh copy = renderer.sharedMesh;
                Assert.That(copy, Is.Not.SameAs(original));
                Assert.That(weights.RewrittenVertexCount, Is.GreaterThan(100));
                AssertWeightsPreservedOutsideFeet(renderer, original, copy, originalCounts, originalWeights, foot,
                    animator.GetBoneTransform(HumanBodyBones.LeftFoot));
                Assert.That(original.GetAllBoneWeights().ToArray(), Is.EqualTo(originalWeights), "원본 메시 가중치는 바뀌면 안 됨");

                // 외부가 보관한 사본 참조가 해제 뒤에도 유효하고, 다시 준비하면 같은 사본을 재사용해야 함.
                weights.Restore();
                Assert.That(renderer.sharedMesh, Is.SameAs(original));
                Assert.That(copy != null, Is.True);
                weights.Apply(animator);
                Assert.That(renderer.sharedMesh, Is.SameAs(copy));
            }
            finally
            {
                weights.Restore();
                Object.DestroyImmediate(instance);
            }
        }

        // 발 계열 합이 0.5 미만인 정점은 영향 목록이 그대로, 모든 정점의 가중치 합은 1이어야 함.
        private static void AssertWeightsPreservedOutsideFeet(SkinnedMeshRenderer renderer, Mesh original, Mesh copy,
            byte[] originalCounts, BoneWeight1[] originalWeights, Transform rightFoot, Transform leftFoot)
        {
            byte[] counts = copy.GetBonesPerVertex().ToArray();
            BoneWeight1[] weights = copy.GetAllBoneWeights().ToArray();
            Transform[] bones = renderer.bones;
            int oldOffset = 0, newOffset = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                float footTotal = 0f, sum = 0f;
                for (int k = 0; k < originalCounts[i]; k++)
                {
                    Transform bone = bones[originalWeights[oldOffset + k].boneIndex];
                    bool isFoot = bone != null && (bone.IsChildOf(rightFoot) || bone.IsChildOf(leftFoot));
                    if (isFoot) footTotal += originalWeights[oldOffset + k].weight;
                }
                for (int k = 0; k < counts[i]; k++) sum += weights[newOffset + k].weight;
                Assert.That(sum, Is.EqualTo(1f).Within(0.0001f), $"정점 {i} 가중치 합");
                if (footTotal < 0.5f)
                {
                    Assert.That(counts[i], Is.EqualTo(originalCounts[i]));
                    for (int k = 0; k < counts[i]; k++)
                        Assert.That(weights[newOffset + k].boneIndex, Is.EqualTo(originalWeights[oldOffset + k].boneIndex));
                }
                oldOffset += originalCounts[i];
                newOffset += counts[i];
            }
        }

        private static SkinnedMeshRenderer FindFootRenderer(GameObject instance, Transform toes)
        {
            foreach (SkinnedMeshRenderer renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (System.Array.IndexOf(renderer.bones, toes) >= 0) return renderer;
            return null;
        }

        // 띠 앞뒤로 선형 혼합하는 합성 신발 정점 표본.
        private static List<float> BuildSamples(float start, float end, out List<float> shares)
        {
            var progress = new List<float>();
            shares = new List<float>();
            for (int i = 0; i < 400; i++)
            {
                float value = i / 399f;
                progress.Add(value);
                shares.Add(Mathf.Clamp01((value - start) / (end - start)));
            }
            return progress;
        }
    }
}
