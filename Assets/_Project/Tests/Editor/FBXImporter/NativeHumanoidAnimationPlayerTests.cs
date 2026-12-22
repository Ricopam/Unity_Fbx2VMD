using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class NativeHumanoidAnimationPlayerTests
    {
        private const string TargetAssetPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private const string ClipAssetPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
        private const string AnimatorControllerAssetPath =
            "Assets/_ManualReference/SampleAnimation/TestAnimator1.controller";
        private const float TransformTolerance = 0.0001f;
        private static readonly HumanBodyBones[] ArmBones =
        {
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm
        };

        [OneTimeSetUp]
        public void EnsureHumanoidClipImport()
        {
            Type configuratorType = typeof(FbxMotion.FBXImporter.FbxEditorFeatureWiring).Assembly.GetType(
                "FbxMotion.FBXImporter.EditorHumanoidClipImportConfigurator",
                throwOnError: false);
            Assert.That(configuratorType, Is.Not.Null,
                "FBX 기준 입력을 Humanoid로 준비하는 Editor 설정기가 필요합니다.");

            MethodInfo method = configuratorType.GetMethod(
                "EnsureHumanoid",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "EnsureHumanoid 메서드가 필요합니다.");
            method.Invoke(null, new object[] { ClipAssetPath });
        }

        [Test]
        public void Given_CompleteHumanoidCurves_When_ConfiguringDefaultReference_Then_UsesSelectivePolicy()
        {
            var retargeterObject = new GameObject("Selective Humanoid Reference Policy Test");

            try
            {
                var retargeter = retargeterObject.AddComponent<FbxMotion.FBXImporter.PoseSpaceRetargeter>();
                retargeter.ConfigureEditorHumanoidMuscleReference(LoadHumanoidClip());

                Assert.That(
                    ReadField<bool>(retargeter, "_useEditorHumanoidMuscleReference"),
                    Is.True,
                    "Humanoid 근육 곡선 기준은 활성화되어야 합니다.");
                Assert.That(
                    ReadField<bool>(retargeter, "_useCompleteEditorHumanoidMuscleReference"),
                    Is.False,
                    "기본 경로가 전체 Native 포즈 덮어쓰기로 자동 승격되면 안 됩니다.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(retargeterObject);
            }
        }

        [Test]
        public void Given_CompleteHumanoidCurves_When_RequestingCompleteReference_Then_UsesCompletePolicy()
        {
            var retargeterObject = new GameObject("Complete Humanoid Reference Policy Test");

            try
            {
                var retargeter = retargeterObject.AddComponent<FbxMotion.FBXImporter.PoseSpaceRetargeter>();
                retargeter.ConfigureEditorHumanoidMuscleReference(
                    LoadHumanoidClip(),
                    shouldUseCompletePoseReference: true);

                Assert.That(
                    ReadField<bool>(retargeter, "_useCompleteEditorHumanoidMuscleReference"),
                    Is.True,
                    "명시적으로 요청한 진단 경로는 전체 Native 포즈 기준을 사용할 수 있어야 합니다.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(retargeterObject);
            }
        }

        [Test]
        public void Given_MissingAnimator_When_Initializing_Then_RejectsRequest()
        {
            object player = CreatePlayer();
            AnimationClip clip = LoadHumanoidClip();

            try
            {
                TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                    () => Invoke(player, "Initialize", null, clip));

                Assert.That(exception.InnerException, Is.TypeOf<ArgumentNullException>());
            }
            finally
            {
                DisposePlayer(player);
            }
        }

        [Test]
        public void Given_NonHumanoidAnimator_When_Initializing_Then_RejectsRequest()
        {
            var target = new GameObject("Native Humanoid Invalid Animator Test");
            object player = CreatePlayer();

            try
            {
                Animator animator = target.AddComponent<Animator>();
                AnimationClip clip = LoadHumanoidClip();

                TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                    () => Invoke(player, "Initialize", animator, clip));

                Assert.That(exception.InnerException, Is.TypeOf<InvalidOperationException>());
            }
            finally
            {
                DisposePlayer(player);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_InactiveTarget_When_Initializing_Then_RejectsRequest()
        {
            // 꺼진 모델은 재생 그래프가 본을 쓰지 않아 멈춘 자세로 준비가 끝나므로 초기화에서 막아야 함.
            GameObject target = InstantiateTarget();
            object player = CreatePlayer();

            try
            {
                target.SetActive(false);
                Animator animator = target.GetComponentInChildren<Animator>(true);
                AnimationClip clip = LoadHumanoidClip();

                TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                    () => Invoke(player, "Initialize", animator, clip));

                Assert.That(exception.InnerException, Is.TypeOf<InvalidOperationException>());
                Assert.That(exception.InnerException.Message, Does.Contain("비활성"));
            }
            finally
            {
                DisposePlayer(player);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_YybAndSatisfactionClip_When_EvaluatingNativeHumanoid_Then_MovesWithoutScaleOrBoneLengthChanges()
        {
            GameObject target = InstantiateTarget();
            object player = CreatePlayer();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                Vector3 rootScale = target.transform.localScale;

                Assert.That(target.GetComponentInChildren<Animation>(true), Is.Null,
                    "기준선 모델은 Legacy Animation/Ghost 재생 경로를 포함하면 안 됩니다.");
                Assert.That(target.GetComponentInChildren<FbxMotion.FBXImporter.PoseSpaceRetargeter>(true), Is.Null,
                    "기준선 모델은 PoseSpaceRetargeter 보정을 포함하면 안 됩니다.");
                Assert.That(target.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty,
                    "원본 FBX 기준선에는 IK 또는 보정 MonoBehaviour가 없어야 합니다.");

                Invoke(player, "Initialize", animator, clip);
                Assert.That(ReadProperty<bool>(player, "IsInitialized"), Is.True);
                Assert.That(ReadProperty<bool>(player, "IsFootIkEnabled"), Is.False);
                Assert.That(ReadProperty<bool>(player, "IsPlayableIkEnabled"), Is.False);

                Invoke(player, "EvaluateAt", 0f);
                Dictionary<HumanBodyBones, BoneSnapshot> firstPose = CaptureHumanoidBoneSnapshots(animator);

                float comparisonTime = Mathf.Clamp(clip.length * 0.35f, 0f, clip.length);
                Invoke(player, "EvaluateAt", comparisonTime);
                Dictionary<HumanBodyBones, BoneSnapshot> comparisonPose = CaptureHumanoidBoneSnapshots(animator);

                int movingBoneCount = CountMovingBones(firstPose, comparisonPose);
                Assert.That(movingBoneCount, Is.GreaterThanOrEqualTo(3),
                    "satisfaction_2 클립이 YYB Humanoid 본에 직접 적용되어 실제 자세 변화가 있어야 합니다.");
                Assert.That(Vector3.Distance(target.transform.localScale, rootScale),
                    Is.LessThanOrEqualTo(TransformTolerance),
                    "Native Humanoid 재생 중 대상 루트 스케일이 바뀌면 안 됩니다.");
                AssertBoneDimensionsUnchanged(firstPose, comparisonPose);
            }
            finally
            {
                DisposePlayer(player);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_SourceAvatar_When_EvaluatingRootMotion_Then_PreservesOriginalFbxDisplacement()
        {
            var sourceAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath);
            Assert.That(sourceAsset, Is.Not.Null);
            GameObject source = UnityEngine.Object.Instantiate(sourceAsset);
            object player = CreatePlayer();

            try
            {
                Animator animator = RequireHumanoidAnimator(source);
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Invoke(player, "Initialize", animator, LoadHumanoidClip());
                Invoke(player, "EvaluateAt", 0f);
                Vector3 origin = hips.position;

                Invoke(player, "EvaluateAt", 10176 / 60f);
                // 원본 FBX의 독립 Legacy·Blender 대조 좌표를 사용해 같은 단위 오류의 재사용을 막음.
                Vector3 originalDisplacement = new Vector3(-1.58926948f, -0.043458165f, -0.083905412f);
                Assert.That(Vector3.Distance(hips.position - origin, originalDisplacement),
                    Is.LessThanOrEqualTo(TransformTolerance),
                    "Humanoid 정규화 좌표를 월드 미터로 오인해 원본 이동량이 늘어나면 안 됩니다.");
            }
            finally
            {
                DisposePlayer(player);
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void Given_ImportedThenDetachedClip_When_Reinitializing_Then_ResetsRootTranslationScale()
        {
            GameObject target = InstantiateTarget();
            object player = CreatePlayer();
            AnimationClip sourceClip = LoadHumanoidClip();
            AnimationClip detachedClip = UnityEngine.Object.Instantiate(sourceClip);

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                Vector3 anchor = animator.transform.position;
                const float sampleTime = 31.1675f;
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(sourceClip);
                AnimationCurve rootX = AnimationUtility.GetEditorCurve(sourceClip,
                    bindings.Single(b => b.type == typeof(Animator) && b.path == "" && b.propertyName == "RootT.x"));
                AnimationCurve rootZ = AnimationUtility.GetEditorCurve(sourceClip,
                    bindings.Single(b => b.type == typeof(Animator) && b.path == "" && b.propertyName == "RootT.z"));
                Vector3 normalizedOffset = new Vector3(rootX.Evaluate(sampleTime) - rootX.Evaluate(0f),
                    0f, rootZ.Evaluate(sampleTime) - rootZ.Evaluate(0f));
                var sourceAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath);
                float sourceScale = RequireHumanoidAnimator(sourceAsset).humanScale;

                Invoke(player, "Initialize", animator, sourceClip);
                Invoke(player, "EvaluateAt", sampleTime);
                Assert.That(Vector3.Distance(animator.transform.position, anchor + normalizedOffset * sourceScale),
                    Is.LessThanOrEqualTo(TransformTolerance));

                Assert.That(AssetDatabase.GetAssetPath(detachedClip), Is.Empty);
                Invoke(player, "Initialize", animator, detachedClip);
                Invoke(player, "EvaluateAt", sampleTime);
                Assert.That(Vector3.Distance(animator.transform.position, anchor + normalizedOffset),
                    Is.LessThanOrEqualTo(TransformTolerance),
                    "원본 에셋 연결이 없는 클립에 이전 FBX의 배율이 남으면 안 됩니다.");
            }
            finally
            {
                DisposePlayer(player);
                UnityEngine.Object.DestroyImmediate(detachedClip);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_InitializedPlayer_When_Disposing_Then_RestoresAnimatorSettings()
        {
            GameObject target = InstantiateTarget();
            object player = CreatePlayer();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                animator.applyRootMotion = true;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                Vector3 originalPosition = animator.transform.position;
                RuntimeAnimatorController originalController =
                    AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                        AnimatorControllerAssetPath);
                Assert.That(originalController, Is.Not.Null,
                    $"AnimatorController를 찾을 수 없습니다: {AnimatorControllerAssetPath}");
                animator.runtimeAnimatorController = originalController;

                Invoke(player, "Initialize", animator, clip);
                Assert.That(animator.runtimeAnimatorController, Is.Null,
                    "Native Playable과 AnimatorController가 같은 본을 동시에 쓰면 안 됩니다.");
                Invoke(player, "EvaluateAt", 31.1675f);
                Assert.That(
                    Vector2.Distance(
                        new Vector2(originalPosition.x, originalPosition.z),
                        new Vector2(animator.transform.position.x, animator.transform.position.z)),
                    Is.GreaterThan(0.1f),
                    "재생 중에는 클립의 RootT XZ 이동이 적용되어야 합니다.");
                DisposePlayer(player);

                Assert.That(ReadProperty<bool>(player, "IsInitialized"), Is.False);
                Assert.That(animator.applyRootMotion, Is.True);
                Assert.That(animator.cullingMode, Is.EqualTo(AnimatorCullingMode.CullUpdateTransforms));
                Assert.That(animator.runtimeAnimatorController, Is.SameAs(originalController));
                Assert.That(animator.transform.position.x,
                    Is.EqualTo(originalPosition.x).Within(TransformTolerance));
                Assert.That(animator.transform.position.z,
                    Is.EqualTo(originalPosition.z).Within(TransformTolerance),
                    "재생기 해제 시 대상 루트의 시작 XZ 위치를 복원해야 합니다.");
            }
            finally
            {
                DisposePlayer(player);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_TargetAnimatorAndHumanoidClip_When_SamplingEditorReference_Then_MatchesNativeBodyRotation()
        {
            GameObject target = InstantiateTarget();
            GameObject baselineTarget = InstantiateTarget();
            object referencePlayer = CreateEditorReferencePlayer();
            object baselinePlayer = CreatePlayer();

            try
            {
                Animator targetAnimator = RequireHumanoidAnimator(target);
                Animator baselineAnimator = RequireHumanoidAnimator(baselineTarget);
                AnimationClip clip = LoadHumanoidClip();
                const float sampleTime = 31.1675f;

                Invoke(referencePlayer, "Initialize", targetAnimator, clip);
                HumanPose referencePose = SampleReferencePose(referencePlayer, sampleTime);

                Invoke(baselinePlayer, "Initialize", baselineAnimator, clip);
                Invoke(baselinePlayer, "EvaluateAt", sampleTime);
                using (var baselineHandler = new HumanPoseHandler(
                    baselineAnimator.avatar,
                    baselineAnimator.transform))
                {
                    var baselinePose = new HumanPose();
                    baselineHandler.GetHumanPose(ref baselinePose);

                    Assert.That(
                        Quaternion.Angle(referencePose.bodyRotation, baselinePose.bodyRotation),
                        Is.LessThanOrEqualTo(TransformTolerance),
                        "Editor reference는 RootQ raw curve가 아니라 Native Humanoid가 해석한 bodyRotation을 제공해야 합니다.");
                    Assert.That(
                        CalculateAverageMuscleDelta(referencePose, baselinePose),
                        Is.LessThanOrEqualTo(TransformTolerance));
                }
            }
            finally
            {
                DisposePlayer(referencePlayer);
                DisposePlayer(baselinePlayer);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(baselineTarget);
            }
        }

        [Test]
        public void Given_RareHumanoidArmFrames_When_ApplyingEditorReferenceRotations_Then_MatchesNativeContinuityWithoutDimensionChanges()
        {
            GameObject target = InstantiateTarget();
            GameObject baselineTarget = InstantiateTarget();
            object referencePlayer = CreateEditorReferencePlayer();
            object baselinePlayer = CreatePlayer();

            try
            {
                Animator targetAnimator = RequireHumanoidAnimator(target);
                Animator baselineAnimator = RequireHumanoidAnimator(baselineTarget);
                AnimationClip clip = LoadHumanoidClip();
                int[][] criticalFramePairs =
                {
                    new[] { 1164, 1165 },
                    new[] { 1283, 1284 },
                    new[] { 2887, 2888 },
                    new[] { 2934, 2935 },
                    new[] { 3357, 3358 }
                };

                Invoke(referencePlayer, "Initialize", targetAnimator, clip);
                Invoke(baselinePlayer, "Initialize", baselineAnimator, clip);

                MethodInfo applyRotationsMethod = referencePlayer.GetType().GetMethod(
                    "TryApplyHumanoidBoneLocalRotationsTo",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.That(applyRotationsMethod, Is.Not.Null,
                    "Native reference가 HumanPose 재해석 뒤 Humanoid 본 회전을 직접 복구해야 합니다.");

                using (var targetHandler = new HumanPoseHandler(
                    targetAnimator.avatar,
                    targetAnimator.transform))
                {
                    foreach (int[] framePair in criticalFramePairs)
                    {
                        Dictionary<HumanBodyBones, Vector3> previousTargetDirections = null;
                        Dictionary<HumanBodyBones, Vector3> previousBaselineDirections = null;

                        foreach (int frame in framePair)
                        {
                            float sampleTime = frame / 30f;
                            HumanPose referencePose = SampleReferencePose(referencePlayer, sampleTime);
                            Invoke(baselinePlayer, "EvaluateAt", sampleTime);

                            targetHandler.SetHumanPose(ref referencePose);
                            Dictionary<HumanBodyBones, BoneSnapshot> beforeApply =
                                CaptureHumanoidBoneSnapshots(targetAnimator);

                            bool applied = (bool)applyRotationsMethod.Invoke(
                                referencePlayer,
                                new object[] { targetAnimator });

                            Assert.That(applied, Is.True,
                                $"frame {frame}에서 Native Humanoid 본 회전 복구가 적용되어야 합니다.");
                            Dictionary<HumanBodyBones, BoneSnapshot> afterApply =
                                CaptureHumanoidBoneSnapshots(targetAnimator);
                            Dictionary<HumanBodyBones, BoneSnapshot> baseline =
                                CaptureHumanoidBoneSnapshots(baselineAnimator);
                            AssertBoneDimensionsUnchanged(beforeApply, afterApply);

                            foreach (HumanBodyBones bone in ArmBones)
                            {
                                Assert.That(afterApply.ContainsKey(bone), Is.True);
                                Assert.That(baseline.ContainsKey(bone), Is.True);
                                Assert.That(
                                    Quaternion.Angle(
                                        afterApply[bone].LocalRotation,
                                        baseline[bone].LocalRotation),
                                    Is.LessThanOrEqualTo(0.01f),
                                    $"frame {frame}의 {bone} 회전은 Native 기준과 같아야 합니다.");
                            }

                            Dictionary<HumanBodyBones, Vector3> currentTargetDirections =
                                CaptureArmSegmentDirections(targetAnimator);
                            Dictionary<HumanBodyBones, Vector3> currentBaselineDirections =
                                CaptureArmSegmentDirections(baselineAnimator);
                            if (previousTargetDirections != null)
                            {
                                foreach (HumanBodyBones bone in ArmBones)
                                {
                                    float targetStep = Vector3.Angle(
                                        previousTargetDirections[bone],
                                        currentTargetDirections[bone]);
                                    float baselineStep = Vector3.Angle(
                                        previousBaselineDirections[bone],
                                        currentBaselineDirections[bone]);
                                    Assert.That(targetStep, Is.EqualTo(baselineStep).Within(0.02f),
                                        $"frame {framePair[0]}->{framePair[1]}의 {bone} 분절 방향 변화량은 Native 기준과 같아야 합니다.");
                                    Assert.That(targetStep, Is.LessThan(90f),
                                        $"frame {framePair[0]}->{framePair[1]}에서 {bone}이 한 프레임에 반전되면 안 됩니다.");
                                }
                            }

                            previousTargetDirections = currentTargetDirections;
                            previousBaselineDirections = currentBaselineDirections;
                        }
                    }
                }
            }
            finally
            {
                DisposePlayer(referencePlayer);
                DisposePlayer(baselinePlayer);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(baselineTarget);
            }
        }

        [Test]
        public void Given_CompleteEditorReferenceFrame_When_RunningArmDeformationGuard_Then_PreservesNativeArmRotations()
        {
            GameObject target = InstantiateTarget();
            var retargeterObject = new GameObject("Editor reference arm guard test");
            object referencePlayer = CreateEditorReferencePlayer();

            try
            {
                Animator targetAnimator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                Invoke(referencePlayer, "Initialize", targetAnimator, clip);

                HumanPose referencePose = SampleReferencePose(referencePlayer, 1164 / 30f);
                using (var targetHandler = new HumanPoseHandler(
                    targetAnimator.avatar,
                    targetAnimator.transform))
                {
                    targetHandler.SetHumanPose(ref referencePose);
                }

                Invoke(
                    referencePlayer,
                    "TryApplyHumanoidBoneLocalRotationsTo",
                    targetAnimator);

                var retargeter = retargeterObject.AddComponent<FbxMotion.FBXImporter.PoseSpaceRetargeter>();
                retargeter.targetAnimator = targetAnimator;
                WriteField(retargeter, "_useCompleteEditorHumanoidMuscleReference", true);
                WriteField(retargeter, "_hasEditorHumanoidPoseReferenceForFrame", true);
                WriteField(retargeter, "_editorHumanoidPoseReferencePlayer", referencePlayer);
                Assert.That(retargeter.IsCompleteEditorHumanoidPoseReferenceActive, Is.True);

                var guard = target.AddComponent<FbxMotion.FBXImporter.HumanoidArmDeformationGuard>();
                guard.Configure(new FbxMotion.FBXImporter.ArmDeformationSettings(
                    clampMusclesToHumanRange: false,
                    enableAnatomicalArmGuard: true,
                    stretchMuscleLimit: 0f,
                    upperArmTwistMuscleLimit: 0.75f,
                    lowerArmTwistMuscleLimit: 0.65f,
                    lockHumanoidBonePositions: true,
                    logCorrections: false,
                    clampArmStretchMuscles: false,
                    lockLimbChildLocalPositions: true,
                    lockLimbChildLocalRotations: false));

                MethodInfo bindMethod = guard.GetType().GetMethod(
                    "BindRetargeter",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.That(bindMethod, Is.Not.Null,
                    "대상 arm guard가 현재 세션 retargeter를 명시적으로 연결받아야 합니다.");
                bindMethod.Invoke(guard, new object[] { retargeter });

                Dictionary<HumanBodyBones, BoneSnapshot> beforeGuard =
                    CaptureHumanoidBoneSnapshots(targetAnimator);
                Invoke(guard, "LateUpdate");
                Dictionary<HumanBodyBones, BoneSnapshot> afterGuard =
                    CaptureHumanoidBoneSnapshots(targetAnimator);

                foreach (HumanBodyBones bone in ArmBones)
                {
                    Assert.That(
                        Quaternion.Angle(
                            beforeGuard[bone].LocalRotation,
                            afterGuard[bone].LocalRotation),
                        Is.LessThanOrEqualTo(0.01f),
                        $"완전한 Editor Native 기준이 적용된 프레임에서 {bone} 회전을 guard가 다시 바꾸면 안 됩니다.");
                }

                AssertBoneDimensionsUnchanged(beforeGuard, afterGuard);
            }
            finally
            {
                DisposePlayer(referencePlayer);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(retargeterObject);
            }
        }

        [Test]
        public void Given_CompleteEditorReferenceFrame_When_RunningArmSwingLimitGuard_Then_PreservesNativeArmRotations()
        {
            GameObject target = InstantiateTarget();
            var retargeterObject = new GameObject("Editor reference arm swing guard test");
            object referencePlayer = CreateEditorReferencePlayer();

            try
            {
                Animator targetAnimator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                Invoke(referencePlayer, "Initialize", targetAnimator, clip);

                HumanPose referencePose = SampleReferencePose(referencePlayer, 2935 / 30f);
                using (var targetHandler = new HumanPoseHandler(
                    targetAnimator.avatar,
                    targetAnimator.transform))
                {
                    targetHandler.SetHumanPose(ref referencePose);
                }

                Invoke(
                    referencePlayer,
                    "TryApplyHumanoidBoneLocalRotationsTo",
                    targetAnimator);

                var retargeter = retargeterObject.AddComponent<FbxMotion.FBXImporter.PoseSpaceRetargeter>();
                retargeter.targetAnimator = targetAnimator;
                WriteField(retargeter, "_useCompleteEditorHumanoidMuscleReference", true);
                WriteField(retargeter, "_hasEditorHumanoidPoseReferenceForFrame", true);
                WriteField(retargeter, "_editorHumanoidPoseReferencePlayer", referencePlayer);
                Assert.That(retargeter.IsCompleteEditorHumanoidPoseReferenceActive, Is.True);

                var guard = target.AddComponent<FbxMotion.FBXImporter.HumanoidArmSwingLimitGuard>();
                guard.Configure(
                    targetAnimator,
                    enabled: true,
                    weight: 0.6f,
                    upperArmDownDot: 0.75f,
                    handHorizontalRatio: 0.05f,
                    handBelowShoulderRatio: 1.5f,
                    reachLimitWeight: 1f,
                    handHorizontalReachRatio: 0.06f,
                    reachMaxHandBelowShoulderRatio: 0f,
                    reachMinElbowAngleAfterApply: 0f,
                    raisedReachLimitWeight: 0f,
                    raisedMinUpperArmDownDot: 0.55f,
                    raisedMaxHandBelowShoulderRatio: 0.05f,
                    raisedMaxHandHorizontalReachRatio: 0f,
                    logCorrectionMessages: false);

                MethodInfo bindMethod = guard.GetType().GetMethod(
                    "BindRetargeter",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.That(bindMethod, Is.Not.Null,
                    "팔 스윙 guard가 현재 세션 retargeter를 명시적으로 연결받아야 합니다.");
                bindMethod.Invoke(guard, new object[] { retargeter });

                Dictionary<HumanBodyBones, BoneSnapshot> beforeBoundGuard =
                    CaptureHumanoidBoneSnapshots(targetAnimator);
                Invoke(guard, "LateUpdate");
                Dictionary<HumanBodyBones, BoneSnapshot> afterBoundGuard =
                    CaptureHumanoidBoneSnapshots(targetAnimator);

                Assert.That(guard.LastLeftApplied, Is.Zero);
                foreach (HumanBodyBones bone in ArmBones)
                {
                    Assert.That(
                        Quaternion.Angle(
                            beforeBoundGuard[bone].LocalRotation,
                            afterBoundGuard[bone].LocalRotation),
                        Is.LessThanOrEqualTo(0.01f),
                        $"완전한 Editor Native 기준이 적용된 프레임에서 {bone} 회전을 swing guard가 다시 바꾸면 안 됩니다.");
                }
            }
            finally
            {
                DisposePlayer(referencePlayer);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(retargeterObject);
            }
        }

        [Test]
        public void Given_VisibleTargetRenderers_When_InitializingEditorReference_Then_DisablesReferenceRenderers()
        {
            GameObject target = InstantiateTarget();
            object referencePlayer = CreateEditorReferencePlayer();

            try
            {
                Invoke(
                    referencePlayer,
                    "Initialize",
                    RequireHumanoidAnimator(target),
                    LoadHumanoidClip());

                GameObject referenceInstance = ReadField<GameObject>(
                    referencePlayer,
                    "_referenceInstance");
                Renderer[] renderers =
                    referenceInstance.GetComponentsInChildren<Renderer>(true);

                Assert.That(renderers, Is.Not.Empty,
                    "Editor pose reference가 실제 Renderer를 가진 모델로 검증되어야 합니다.");
                Assert.That(renderers.All(renderer => !renderer.enabled), Is.True,
                    "숨김 pose reference의 Renderer는 캡처에 섞이지 않도록 모두 비활성화되어야 합니다.");
            }
            finally
            {
                DisposePlayer(referencePlayer);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_NativeBaselineTemporaryTarget_When_CleaningUp_Then_DestroysObjectImmediately()
        {
            var target = new GameObject("Native Humanoid Baseline Target");

            try
            {
                Type runnerType = typeof(FbxMotion.FBXImporter.UnityManualRefreshGuard).Assembly.GetType(
                    "FbxMotion.FBXImporter.NativeHumanoidPlaybackBaselineRunner",
                    throwOnError: false);
                Assert.That(runnerType, Is.Not.Null,
                    "Native Humanoid 기준선 runner가 필요합니다.");

                MethodInfo cleanupMethod = runnerType.GetMethod(
                    "DestroyTemporaryTarget",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.That(cleanupMethod, Is.Not.Null,
                    "기준선 임시 대상을 명시적으로 정리하는 메서드가 필요합니다.");

                cleanupMethod.Invoke(null, new object[] { target });

                Assert.That(target == null, Is.True,
                    "기준선 임시 대상은 실행 종료 시 즉시 파괴되어야 합니다.");
            }
            finally
            {
                if (target != null)
                {
                    UnityEngine.Object.DestroyImmediate(target);
                }
            }
        }

        private static object CreatePlayer()
        {
            Type playerType = typeof(FbxMotion.FBXImporter.FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.NativeHumanoidAnimationPlayer",
                throwOnError: false);
            Assert.That(playerType, Is.Not.Null,
                "모델 중립 Unity Native Humanoid 재생기 타입이 필요합니다.");
            return Activator.CreateInstance(playerType, nonPublic: true);
        }

        private static object CreateEditorReferencePlayer()
        {
            Type playerType = typeof(FbxMotion.FBXImporter.FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.HumanoidPoseReferencePlayer",
                throwOnError: false);
            Assert.That(playerType, Is.Not.Null,
                "기존 Native Humanoid 재생기를 재사용하는 Editor pose reference player가 필요합니다.");
            return Activator.CreateInstance(playerType, nonPublic: true);
        }

        private static HumanPose SampleReferencePose(object player, float timeSeconds)
        {
            MethodInfo method = player.GetType().GetMethod(
                "TryEvaluateAt",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "TryEvaluateAt 메서드가 필요합니다.");

            object[] arguments = { timeSeconds, new HumanPose() };
            bool sampled = (bool)method.Invoke(player, arguments);
            Assert.That(sampled, Is.True);
            return (HumanPose)arguments[1];
        }

        private static float CalculateAverageMuscleDelta(HumanPose left, HumanPose right)
        {
            Assert.That(left.muscles, Is.Not.Null);
            Assert.That(right.muscles, Is.Not.Null);
            Assert.That(left.muscles.Length, Is.EqualTo(right.muscles.Length));

            float sum = 0f;
            for (int i = 0; i < left.muscles.Length; i++)
            {
                sum += Mathf.Abs(left.muscles[i] - right.muscles[i]);
            }

            return left.muscles.Length > 0 ? sum / left.muscles.Length : 0f;
        }

        private static object Invoke(object target, string methodName, params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, $"{methodName} 메서드가 필요합니다.");
            return method.Invoke(target, PadOptionalArguments(method, arguments));
        }

        // 선택 인자가 추가된 메서드도 기존 인자 수로 호출할 수 있게 빠진 선택 인자를 Type.Missing으로 채움.
        private static object[] PadOptionalArguments(MethodInfo method, object[] arguments)
        {
            ParameterInfo[] parameters = method.GetParameters();
            if (arguments == null || arguments.Length >= parameters.Length) return arguments;
            var padded = new object[parameters.Length];
            Array.Copy(arguments, padded, arguments.Length);
            for (int i = arguments.Length; i < parameters.Length; i++) padded[i] = Type.Missing;
            return padded;
        }

        private static T ReadProperty<T>(object target, string propertyName)
        {
            PropertyInfo property = target.GetType().GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(property, Is.Not.Null, $"{propertyName} 속성이 필요합니다.");
            return (T)property.GetValue(target);
        }

        private static T ReadField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"{fieldName} 필드가 필요합니다.");
            return (T)field.GetValue(target);
        }

        private static void WriteField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"{fieldName} 필드가 필요합니다.");
            field.SetValue(target, value);
        }

        private static void DisposePlayer(object player)
        {
            if (player == null)
            {
                return;
            }

            Invoke(player, "Dispose");
        }

        private static GameObject InstantiateTarget()
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(TargetAssetPath);
            Assert.That(source, Is.Not.Null, $"YYB 기준 모델을 찾을 수 없습니다: {TargetAssetPath}");

            GameObject target = UnityEngine.Object.Instantiate(source);
            target.name = "Native Humanoid Baseline Target";
            target.hideFlags = HideFlags.HideAndDontSave;
            target.SetActive(true);
            return target;
        }

        private static Animator RequireHumanoidAnimator(GameObject target)
        {
            Animator animator = target.GetComponentInChildren<Animator>(true);
            Assert.That(animator, Is.Not.Null, "기준 모델에 Animator가 필요합니다.");
            Assert.That(animator.avatar, Is.Not.Null, "기준 모델에 Avatar가 필요합니다.");
            Assert.That(animator.avatar.isValid && animator.avatar.isHuman, Is.True,
                "기준 모델은 유효한 Humanoid Avatar를 사용해야 합니다.");
            return animator;
        }

        private static AnimationClip LoadHumanoidClip()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(ClipAssetPath);
            var diagnostics = new List<string>();
            foreach (UnityEngine.Object asset in assets)
            {
                if (asset is AnimationClip inspectedClip)
                {
                    diagnostics.Add(
                        $"{inspectedClip.name}: humanMotion={inspectedClip.humanMotion}, " +
                        $"legacy={inspectedClip.legacy}, length={inspectedClip.length:F3}");
                }
                else if (asset != null)
                {
                    diagnostics.Add($"{asset.name}: type={asset.GetType().FullName}");
                }

                if (asset is AnimationClip clip &&
                    !clip.name.StartsWith("__", StringComparison.Ordinal) &&
                    clip.humanMotion)
                {
                    return clip;
                }
            }

            Assert.Fail(
                $"Humanoid AnimationClip을 찾을 수 없습니다: {ClipAssetPath}. " +
                $"하위 자산: {string.Join("; ", diagnostics)}");
            return null;
        }

        private static Dictionary<HumanBodyBones, BoneSnapshot> CaptureHumanoidBoneSnapshots(Animator animator)
        {
            var snapshots = new Dictionary<HumanBodyBones, BoneSnapshot>();
            for (HumanBodyBones bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
            {
                Transform transform = animator.GetBoneTransform(bone);
                if (transform == null)
                {
                    continue;
                }

                snapshots[bone] = new BoneSnapshot(
                    transform.localPosition.magnitude,
                    transform.localRotation,
                    transform.localScale);
            }

            return snapshots;
        }

        private static int CountMovingBones(
            IReadOnlyDictionary<HumanBodyBones, BoneSnapshot> firstPose,
            IReadOnlyDictionary<HumanBodyBones, BoneSnapshot> comparisonPose)
        {
            int count = 0;
            foreach (KeyValuePair<HumanBodyBones, BoneSnapshot> entry in firstPose)
            {
                if (comparisonPose.TryGetValue(entry.Key, out BoneSnapshot comparison) &&
                    Quaternion.Angle(entry.Value.LocalRotation, comparison.LocalRotation) > 0.5f)
                {
                    count++;
                }
            }

            return count;
        }

        private static Dictionary<HumanBodyBones, Vector3> CaptureArmSegmentDirections(
            Animator animator)
        {
            var directions = new Dictionary<HumanBodyBones, Vector3>
            {
                [HumanBodyBones.LeftUpperArm] = ResolveSegmentDirection(
                    animator,
                    HumanBodyBones.LeftUpperArm,
                    HumanBodyBones.LeftLowerArm),
                [HumanBodyBones.LeftLowerArm] = ResolveSegmentDirection(
                    animator,
                    HumanBodyBones.LeftLowerArm,
                    HumanBodyBones.LeftHand),
                [HumanBodyBones.RightUpperArm] = ResolveSegmentDirection(
                    animator,
                    HumanBodyBones.RightUpperArm,
                    HumanBodyBones.RightLowerArm),
                [HumanBodyBones.RightLowerArm] = ResolveSegmentDirection(
                    animator,
                    HumanBodyBones.RightLowerArm,
                    HumanBodyBones.RightHand)
            };

            return directions;
        }

        private static Vector3 ResolveSegmentDirection(
            Animator animator,
            HumanBodyBones startBone,
            HumanBodyBones endBone)
        {
            Transform start = animator.GetBoneTransform(startBone);
            Transform end = animator.GetBoneTransform(endBone);
            Assert.That(start, Is.Not.Null);
            Assert.That(end, Is.Not.Null);

            Vector3 direction = end.position - start.position;
            Assert.That(direction.sqrMagnitude, Is.GreaterThan(0.000001f));
            return direction.normalized;
        }

        private static void AssertBoneDimensionsUnchanged(
            IReadOnlyDictionary<HumanBodyBones, BoneSnapshot> firstPose,
            IReadOnlyDictionary<HumanBodyBones, BoneSnapshot> comparisonPose)
        {
            foreach (KeyValuePair<HumanBodyBones, BoneSnapshot> entry in firstPose)
            {
                Assert.That(comparisonPose.ContainsKey(entry.Key), Is.True,
                    $"재생 후 {entry.Key} Humanoid 본이 사라지면 안 됩니다.");
                BoneSnapshot comparison = comparisonPose[entry.Key];

                Assert.That(Vector3.Distance(entry.Value.LocalScale, comparison.LocalScale),
                    Is.LessThanOrEqualTo(TransformTolerance),
                    $"{entry.Key} 본의 localScale이 바뀌면 안 됩니다.");

                if (entry.Key != HumanBodyBones.Hips)
                {
                    Assert.That(Mathf.Abs(entry.Value.LocalPositionMagnitude - comparison.LocalPositionMagnitude),
                        Is.LessThanOrEqualTo(TransformTolerance),
                        $"{entry.Key} 본 길이가 바뀌면 안 됩니다.");
                }
            }
        }

        private readonly struct BoneSnapshot
        {
            internal BoneSnapshot(
                float localPositionMagnitude,
                Quaternion localRotation,
                Vector3 localScale)
            {
                LocalPositionMagnitude = localPositionMagnitude;
                LocalRotation = localRotation;
                LocalScale = localScale;
            }

            internal float LocalPositionMagnitude { get; }
            internal Quaternion LocalRotation { get; }
            internal Vector3 LocalScale { get; }
        }
    }
}
