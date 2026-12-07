using System;
using System.Linq;
using System.Reflection;
using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// 클립 전체 발 계획 경로가 실제 모션 전 프레임에서 다리를 망가뜨리지 않는지 검증함.
    /// 밑창이 바닥에 닿는지와 미끄럼 억제는 ClipFootSolverTests가 풀이 단위로 검증함.
    /// </summary>
    // 12,468프레임을 보정 전·후로 두 번씩 평가해 기본 제한 180초를 넘김.
    [Timeout(900000)]
    public class ClipFootPlanPlaybackQualityTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public | BindingFlags.NonPublic;
        private const string ClipPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
        private const string ModelPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        // 계획이 다리 길이를 바꾸지 않는지 보는 허용 오차(m). 다리 풀이는 회전만 바꿈.
        private const float MaximumLegLengthChangeMeters = 0.0001f;
        // 보정 전보다 발목이 한 프레임에 이만큼(m) 더 움직이면 계획이 만든 급변으로 셈. 실측 최대 6.4mm(f5707)의 약 2배.
        private const float AddedAnkleStepMeters = 0.015f;
        // 보정 전에는 앞으로 굽던 무릎이 이 각도(도)보다 더 뒤로 꺾이면 계획이 만든 반전으로 셈.
        private const float BackwardKneeDegrees = -5f;
        // 2026-12-07 YYB·satisfaction_2 실측: 다리 길이 변화 0.000mm, 추가 급변 0프레임, 추가 무릎 반전 0프레임.
        private const int MaximumAddedAnkleStepFrames = 0;
        private const int MaximumAddedKneeInversionFrames = 0;

        [Test]
        public void Given_ClipFootPlan_When_EvaluatingAllFrames_Then_LegsStayStable()
        {
            GameObject clipModelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ClipPath);
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 회귀 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(ClipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));

            var floor = new GameObject("발 계획 전 프레임 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
            var pipelineObject = new GameObject("발 계획 전 프레임 검증") { hideFlags = HideFlags.HideAndDontSave };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            target.transform.position = Vector3.zero;
            foreach (MonoBehaviour script in target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                script.enabled = false;
            }
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                animator.enabled = true;
                pipeline.targetCharacter = target;
                pipeline.UseClipFootPlan = true;
                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback", animator, clip, "runtime-motion", imported, ClipPath);
                object controller = Field(pipeline, "_humanoidMotionPlaybackController");
                Assert.That((bool)Property(controller, "IsClipFootPlanActive"), Is.True, "클립 전체 발 계획 경로가 실제로 쓰여야 함");

                var legs = new[]
                {
                    new Leg(animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                    new Leg(animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
                };
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                var sourceAnkles = new Vector3[2];
                var sourceKnees = new float[2];
                Action captureSource = () =>
                {
                    for (int side = 0; side < 2; side++)
                    {
                        sourceAnkles[side] = legs[side].Foot.position;
                        sourceKnees[side] = legs[side].KneeAngle(hips.right);
                    }
                };

                int lastFrame = Mathf.CeilToInt(clip.length * clip.frameRate);
                int nonFiniteFrames = 0, addedStepFrames = 0, addedInversionFrames = 0;
                int worstStepFrame = -1, worstKneeFrame = -1;
                float maximumLengthChange = 0f, maximumAddedStep = 0f, worstAddedKnee = 0f;
                var previousAnkles = new Vector3[2];
                var previousSourceAnkles = new Vector3[2];
                for (int frame = 0; frame <= lastFrame; frame++)
                {
                    Assert.That(pipeline.TrySeekImportedMotionFrame(frame), Is.True, $"{frame}프레임 탐색");
                    Assert.That((bool)Invoke(controller, "TryCapturePoseBeforeFootStabilization", captureSource), Is.True);
                    bool isFinite = true;
                    for (int side = 0; side < 2; side++)
                    {
                        Leg leg = legs[side];
                        Vector3 ankle = leg.Foot.position;
                        isFinite &= IsFinite(ankle) && IsFinite(leg.Lower.position) && IsFinite(hips.position);
                        maximumLengthChange = Mathf.Max(maximumLengthChange, leg.LengthChange());
                        if (frame > 0)
                        {
                            float addedStep = Vector3.Distance(ankle, previousAnkles[side]) -
                                Vector3.Distance(sourceAnkles[side], previousSourceAnkles[side]);
                            if (addedStep > maximumAddedStep) { maximumAddedStep = addedStep; worstStepFrame = frame; }
                            if (addedStep > AddedAnkleStepMeters) addedStepFrames++;
                        }
                        float knee = leg.KneeAngle(hips.right);
                        bool isAddedInversion = sourceKnees[side] >= 0f && knee < BackwardKneeDegrees;
                        if (isAddedInversion) addedInversionFrames++;
                        if (sourceKnees[side] >= 0f && knee < worstAddedKnee) { worstAddedKnee = knee; worstKneeFrame = frame; }
                        previousAnkles[side] = ankle;
                        previousSourceAnkles[side] = sourceAnkles[side];
                    }
                    if (!isFinite) nonFiniteFrames++;
                }

                Debug.Log($"발 계획 전 프레임 실측: 다리 길이 변화 최대 {maximumLengthChange * 1000f:F3}mm, " +
                    $"발목 추가 이동 최대 {maximumAddedStep * 1000f:F1}mm(f{worstStepFrame}), 추가 급변 {addedStepFrames}프레임, " +
                    $"추가 무릎 꺾임 최악 {worstAddedKnee:F1}도(f{worstKneeFrame}), 추가 반전 {addedInversionFrames}프레임");
                Assert.That(nonFiniteFrames, Is.Zero, "유한하지 않은 본 위치가 없어야 함");
                Assert.That(maximumLengthChange, Is.LessThan(MaximumLegLengthChangeMeters), "계획이 다리 길이를 바꾸지 않아야 함");
                Assert.That(addedStepFrames, Is.LessThanOrEqualTo(MaximumAddedAnkleStepFrames),
                    $"보정 전보다 발목이 급하게 움직인 프레임이 늘지 않아야 함(최대 {maximumAddedStep * 1000f:F1}mm, f{worstStepFrame})");
                Assert.That(addedInversionFrames, Is.LessThanOrEqualTo(MaximumAddedKneeInversionFrames),
                    $"보정 전에 앞으로 굽던 무릎이 뒤로 꺾인 프레임이 없어야 함(최악 {worstAddedKnee:F1}도, f{worstKneeFrame})");
            }
            finally
            {
                Object.DestroyImmediate(imported);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipelineObject);
                Object.DestroyImmediate(floor);
            }
        }

        private sealed class Leg
        {
            internal readonly Transform Upper, Lower, Foot;
            private readonly float _upperLength, _lowerLength;

            internal Leg(Animator animator, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones foot)
            {
                Upper = animator.GetBoneTransform(upper);
                Lower = animator.GetBoneTransform(lower);
                Foot = animator.GetBoneTransform(foot);
                _upperLength = Vector3.Distance(Upper.position, Lower.position);
                _lowerLength = Vector3.Distance(Lower.position, Foot.position);
            }

            internal float LengthChange() => Mathf.Max(
                Mathf.Abs(Vector3.Distance(Upper.position, Lower.position) - _upperLength),
                Mathf.Abs(Vector3.Distance(Lower.position, Foot.position) - _lowerLength));

            // 골반 오른쪽 축 기준 무릎 굽힘 각도. 양수가 앞으로 굽은 정상 방향임.
            internal float KneeAngle(Vector3 hipsRight) => Vector3.SignedAngle(
                (Lower.position - Upper.position).normalized, (Foot.position - Lower.position).normalized, hipsRight);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static object Invoke(object target, string name, params object[] args) =>
            target.GetType().GetMethod(name, Flags).Invoke(target, args);

        private static object Property(object target, string name) =>
            target.GetType().GetProperty(name, Flags).GetValue(target);

        private static object Field(object target, string name) =>
            target.GetType().GetField(name, Flags).GetValue(target);
    }
}
