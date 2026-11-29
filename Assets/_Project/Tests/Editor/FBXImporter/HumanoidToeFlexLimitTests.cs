using System.Collections.Generic;
using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidToeFlexLimitTests
    {
        private const string ModelPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private const int ToeMuscleIndex = 28;

        [Test]
        public void Given_NarrowBand_When_Resolving_Then_KeepsDefaultLimit()
        {
            HumanoidToeFlexLimit.Band band = HumanoidToeFlexLimit.MeasureBand(
                BuildSamples(0.70f, 0.80f, out List<float> weights), weights);

            Assert.That(band.IsValid, Is.True);
            Assert.That(band.Width, Is.EqualTo(0.10f).Within(0.051f));
            Assert.That(HumanoidToeFlexLimit.ResolveUpLimit(band), Is.EqualTo(HumanoidToeFlexLimit.DefaultUpLimitDeg));
        }

        [Test]
        public void Given_WideBand_When_Resolving_Then_ReducesLimitWithinRange()
        {
            HumanoidToeFlexLimit.Band band = HumanoidToeFlexLimit.MeasureBand(
                BuildSamples(0.60f, 0.90f, out List<float> weights), weights);
            float limit = HumanoidToeFlexLimit.ResolveUpLimit(band);

            Assert.That(band.IsValid, Is.True);
            Assert.That(band.Width, Is.GreaterThan(0.15f));
            Assert.That(limit, Is.LessThan(HumanoidToeFlexLimit.DefaultUpLimitDeg));
            Assert.That(limit, Is.GreaterThanOrEqualTo(HumanoidToeFlexLimit.MinimumUpLimitDeg));
        }

        [Test]
        public void Given_RigidShoe_When_Measuring_Then_IsInvalidAndKeepsDefault()
        {
            var progress = new List<float>();
            var weights = new List<float>();
            for (int i = 0; i < 200; i++) { progress.Add(i / 199f); weights.Add(0f); }

            HumanoidToeFlexLimit.Band band = HumanoidToeFlexLimit.MeasureBand(progress, weights);

            Assert.That(band.IsValid, Is.False);
            Assert.That(HumanoidToeFlexLimit.ResolveUpLimit(band), Is.EqualTo(HumanoidToeFlexLimit.DefaultUpLimitDeg));
        }

        [Test]
        public void Given_ToeWeightAtHeel_When_Measuring_Then_IsInvalid()
        {
            List<float> progress = BuildSamples(0.60f, 0.90f, out List<float> weights);
            for (int i = 0; i < progress.Count; i++)
                if (progress[i] < 0.1f) weights[i] = 0.8f;

            Assert.That(HumanoidToeFlexLimit.MeasureBand(progress, weights).IsValid, Is.False);
        }

        [Test]
        public void Given_TooFewSamples_When_Measuring_Then_IsInvalid()
        {
            var progress = new List<float> { 0f, 0.5f, 1f };
            var weights = new List<float> { 0f, 0.5f, 1f };

            Assert.That(HumanoidToeFlexLimit.MeasureBand(progress, weights).IsValid, Is.False);
        }

        [Test]
        public void Given_WideBandModel_When_Applying_Then_ScalesOnlyToeAndRestoresAvatar()
        {
            GameObject instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath));
            instance.hideFlags = HideFlags.HideAndDontSave;
            var limit = new HumanoidToeFlexLimit();
            try
            {
                Animator animator = instance.GetComponentInChildren<Animator>(true);
                Avatar original = animator.avatar;
                int leftToes = (int)HumanBodyBones.LeftToes;
                Quaternion restToe = animator.GetBoneTransform(HumanBodyBones.LeftToes).localRotation;
                HumanPose pose = BuildPose(animator, original);
                Quaternion[] expected = ApplyAndRead(animator, original, pose);

                limit.Apply(animator);
                Avatar limited = animator.avatar;
                Assert.That(limited, Is.Not.SameAs(original));
                Assert.That(limit.LeftUpLimitDeg, Is.LessThan(HumanoidToeFlexLimit.DefaultUpLimitDeg));
                Quaternion[] actual = ApplyAndRead(animator, limited, pose);

                // 발가락 젖힘은 한계 비율만큼 비례로 줄고, 나머지 뼈는 그대로여야 함.
                float ratio = limit.LeftUpLimitDeg / HumanoidToeFlexLimit.DefaultUpLimitDeg;
                Assert.That(Quaternion.Angle(restToe, actual[leftToes]),
                    Is.EqualTo(Quaternion.Angle(restToe, expected[leftToes]) * ratio).Within(1f));
                for (int bone = 0; bone < (int)HumanBodyBones.LastBone; bone++)
                {
                    bool isUnmapped = animator.GetBoneTransform((HumanBodyBones)bone) == null;
                    if (isUnmapped || bone == leftToes || bone == (int)HumanBodyBones.RightToes) continue;
                    Assert.That(Quaternion.Angle(expected[bone], actual[bone]), Is.LessThan(0.01f),
                        ((HumanBodyBones)bone).ToString());
                }

                // 외부가 보관한 Avatar 참조가 해제 뒤에도 유효하고, 재준비 시 같은 Avatar를 재사용해야 함.
                limit.Restore();
                Assert.That(animator.avatar, Is.SameAs(original));
                Assert.That(limited != null && limited.isValid, Is.True);
                limit.Apply(animator);
                Assert.That(animator.avatar, Is.SameAs(limited));
                limit.Restore();
            }
            finally
            {
                limit.Restore();
                Object.DestroyImmediate(instance);
            }
        }

        // 띠 앞뒤로 선형 혼합하는 합성 발 정점 표본.
        private static List<float> BuildSamples(float start, float end, out List<float> weights)
        {
            var progress = new List<float>();
            weights = new List<float>();
            for (int i = 0; i < 400; i++)
            {
                float value = i / 399f;
                progress.Add(value);
                weights.Add(Mathf.Clamp01((value - start) / (end - start)));
            }
            return progress;
        }

        // 다리·발가락을 함께 움직인 임의 자세(왼발가락은 위로 젖힘).
        private static HumanPose BuildPose(Animator animator, Avatar avatar)
        {
            using var handler = new HumanPoseHandler(avatar, animator.transform);
            var pose = new HumanPose();
            handler.GetHumanPose(ref pose);
            for (int i = 0; i < pose.muscles.Length; i++)
                pose.muscles[i] = Mathf.Sin(i * 1.7f) * 0.3f;
            pose.muscles[ToeMuscleIndex] = -0.8f;
            return pose;
        }

        private static Quaternion[] ApplyAndRead(Animator animator, Avatar avatar, HumanPose pose)
        {
            using var handler = new HumanPoseHandler(avatar, animator.transform);
            handler.SetHumanPose(ref pose);
            var rotations = new Quaternion[(int)HumanBodyBones.LastBone];
            for (int bone = 0; bone < rotations.Length; bone++)
            {
                Transform transform = animator.GetBoneTransform((HumanBodyBones)bone);
                if (transform != null) rotations[bone] = transform.localRotation;
            }
            return rotations;
        }
    }
}
