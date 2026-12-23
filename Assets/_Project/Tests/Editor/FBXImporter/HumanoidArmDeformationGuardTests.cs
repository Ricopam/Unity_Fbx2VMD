using FbxMotion.FBXImporter;
using NUnit.Framework;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidArmDeformationGuardTests
    {
        private const string ModelPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";

        [Test]
        public void Given_MovedAndScaledArmBone_When_GuardRuns_Then_RestoresLengthAndScale()
        {
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            Assert.That(asset, Is.Not.Null, ModelPath);
            GameObject target = Object.Instantiate(asset);
            try
            {
                target.SetActive(true);
                HumanoidArmDeformationGuard guard = target.AddComponent<HumanoidArmDeformationGuard>();
                guard.RecaptureBaseline();
                Transform lowerArm = target.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Vector3 position = lowerArm.localPosition;
                Vector3 scale = lowerArm.localScale;

                lowerArm.localPosition = position * 1.5f;
                lowerArm.localScale = scale * 0.5f;
                typeof(HumanoidArmDeformationGuard)
                    .GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(guard, null);

                Assert.That(Vector3.Distance(lowerArm.localPosition, position), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(lowerArm.localScale, scale), Is.LessThan(0.001f));
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_ExcessiveArmTwist_When_Clamping_Then_LimitsTwistAndKeepsStretch()
        {
            int twist = System.Array.IndexOf(HumanTrait.MuscleName, "Left Forearm Twist In-Out");
            int stretch = System.Array.IndexOf(HumanTrait.MuscleName, "Left Forearm Stretch");
            var pose = new HumanPose { muscles = new float[HumanTrait.MuscleCount] };
            pose.muscles[twist] = 1.4f;
            pose.muscles[stretch] = 1.2f;

            int changed = HumanoidArmDeformationGuard.ClampAnatomicalArmMuscles(ref pose, 0f, 0.75f, 0.65f);

            Assert.That(changed, Is.EqualTo(1));
            Assert.That(pose.muscles[twist], Is.EqualTo(0.65f).Within(0.0001f));
            Assert.That(pose.muscles[stretch], Is.EqualTo(1.2f).Within(0.0001f));
        }
    }
}
