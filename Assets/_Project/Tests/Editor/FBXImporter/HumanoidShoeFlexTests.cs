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
            // 중심에서 띠 폭 절반 거리: 밑창(0.11)은 이미 발가락 100%, 발등(0.20)은 아직 섞임.
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center + 0.12f, 0f, center), Is.EqualTo(1f));
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center + 0.12f, 1f, center), Is.InRange(0.6f, 0.99f));
            // 밑창도 한 줄에서 날카롭게 꺾이지 않고 둥글게 접혀야 함(띠 폭 0.10에서는 여기서 이미 100%였음).
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center + 0.06f, 0f, center), Is.InRange(0.6f, 0.99f));
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center, 0.5f, center), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(HumanoidShoeFlexProfile.ResolveToeShare(center - 0.30f, 1f, center), Is.EqualTo(0f));
        }

        // 섞이던 중심, 발가락 뼈 자리, 안쪽과 바깥쪽에서 접히는 중심.
        [TestCase(0.744f, 0.621f, 0.72f, 0.66f)]
        [TestCase(0.744f, 0.70f, 0.72f, 0.70f)]
        [TestCase(0.60f, 0.65f, 0.60f, 0.60f)]
        public void Given_InnerAndOuterSide_When_ResolvingCenter_Then_OuterFoldsBehindButNeverBehindToeBone(
            float measured, float toeBone, float inner, float outer)
        {
            Assert.That(HumanoidShoeFlexProfile.ResolveCenter(measured, 0f, toeBone), Is.EqualTo(inner).Within(0.0001f));
            Assert.That(HumanoidShoeFlexProfile.ResolveCenter(measured, 1f, toeBone), Is.EqualTo(outer).Within(0.0001f));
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

        [TestCase(HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightFoot)]
        [TestCase(HumanBodyBones.RightFoot, HumanBodyBones.RightToes, HumanBodyBones.LeftFoot)]
        public void Given_YybModel_When_Applying_Then_OuterSideOfEachShoeFoldsBehindInnerSide(
            HumanBodyBones footBone, HumanBodyBones toesBone, HumanBodyBones otherFootBone)
        {
            GameObject instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath));
            instance.hideFlags = HideFlags.HideAndDontSave;
            var weights = new HumanoidShoeFlexWeights();
            try
            {
                Animator animator = instance.GetComponentInChildren<Animator>(true);
                weights.Apply(animator);
                HumanoidShoeVertices shoe = HumanoidShoeVertices.Collect(animator,
                    instance.GetComponentsInChildren<SkinnedMeshRenderer>(true), footBone, toesBone);
                // 바깥쪽은 반대쪽 발에서 먼 쪽.
                Vector3 center = shoe.FootBind.GetPosition();
                Vector3 outward = Vector3.ProjectOnPlane(center - animator.GetBoneTransform(otherFootBone).position, shoe.Forward);
                outward = Vector3.ProjectOnPlane(outward, shoe.Up).normalized;
                List<float> along = shoe.Worlds.ConvertAll(world => Vector3.Dot(world, shoe.Forward));
                float back = Mathf.Min(along.ToArray()), front = Mathf.Max(along.ToArray());
                float inner = 0f, outer = 0f;
                int innerCount = 0, outerCount = 0;
                for (int i = 0; i < along.Count; i++)
                {
                    float progress = Mathf.InverseLerp(back, front, along[i]), side = Vector3.Dot(shoe.Worlds[i] - center, outward);
                    bool isOnFoldLine = progress > 0.64f && progress < 0.74f;
                    if (isOnFoldLine && side > 0.02f) { outer += shoe.ToeShares[i]; outerCount++; }
                    if (isOnFoldLine && side < -0.02f) { inner += shoe.ToeShares[i]; innerCount++; }
                }

                Assert.That(innerCount, Is.GreaterThan(0));
                Assert.That(outerCount, Is.GreaterThan(0));
                Assert.That(outer / outerCount, Is.GreaterThan(inner / innerCount + 0.1f), "바깥쪽이 먼저 발가락을 따라 접혀야 함");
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
