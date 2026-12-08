using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// 빌드 재생 경로(PrepareRuntimeHumanoidPlayback)가 에디터 의존 없이
    /// 재생 컨트롤러와 하체 보정 스택을 준비하는지 검증한다.
    /// </summary>
    // 12,468프레임 클립의 전 프레임 준비·탐색은 기본 제한 180초를 넘길 수 있어 제한을 늘림.
    [Timeout(600000)]
    public class RuntimeHumanoidPlaybackPreparationTests
    {
        private const BindingFlags Flags = BindingFlags.Instance |
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private const string ClipPath =
            "Assets/Resources/Import_FBX/satisfaction_2.fbx";
        private const string ModelPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";

        [Test]
        public void Given_RuntimeImport_When_PreparingPlayback_Then_ReachesReadyWithCorrectionStack()
        {
            GameObject clipModelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ClipPath);
            GameObject modelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 런타임 준비 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(ClipPath)
                .OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__",
                    StringComparison.Ordinal));

            var pipelineObject = new GameObject("런타임 재생 경로 검증")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            // 런타임 임포트 결과물은 Assimp 인스턴스지만 계약은 Animator+렌더러뿐이라
            // 에셋 인스턴스로 동일 경로를 검증한다.
            GameObject target = Object.Instantiate(modelAsset);
            // 비활성으로 저장된 모델은 Animator가 본을 쓰지 않아 멈춘 자세만 검증하게 되므로 켬.
            target.SetActive(true);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                pipeline.targetCharacter = target;

                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback",
                    animator, clip, "runtime-motion", imported, ClipPath);

                Assert.That(Property(pipeline, "SessionState").ToString(),
                    Is.EqualTo("Ready"),
                    $"준비 실패 메시지: {Property(pipeline, "LastSessionMessage")}");
                Assert.That(pipeline.ImportedMotionClipLengthSeconds,
                    Is.GreaterThan(0f));

                object controller = Field(pipeline,
                    "_humanoidMotionPlaybackController");
                Assert.That(controller, Is.Not.Null);
                Assert.That((bool)Property(controller, "IsPrepared"), Is.True);
                Assert.That(Field(controller, "_groundResponse"), Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(imported);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipelineObject);
            }
        }

        [Test]
        public void Given_SourceModel_When_ConfigureRuntimePoseReference_Then_PlayerIsReady()
        {
            GameObject clipModelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ClipPath);
            if (clipModelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 런타임 참조 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(ClipPath)
                .OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__",
                    StringComparison.Ordinal));

            var host = new GameObject("런타임 포즈 참조 검증")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var retargeter = host.AddComponent<PoseSpaceRetargeter>();
            try
            {
                // 빌드에서 호출되는 것과 동일한 진입점 — 에셋 인스턴스로 계약을 검증한다.
                Invoke(retargeter, "ConfigureRuntimeHumanoidPoseReference",
                    clipModelAsset, clip);

                object player = Field(retargeter,
                    "_editorHumanoidPoseReferencePlayer");
                Assert.That(player, Is.Not.Null);
                Assert.That((bool)Property(player, "IsInitialized"), Is.True);
                Assert.That((bool)Field(retargeter,
                        "_useCompleteEditorHumanoidMuscleReference"), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void Given_ClipFootPlan_When_SeekingAcrossBendMarginSpan_Then_RightKneeKeepsForwardSide()
        {
            // 보정 전 자세의 오른 무릎이 뒤로 꺾인 구간(f870~894) — 그 굽힘 방향 그대로 다리를 풀면
            // 발을 올릴 때 무릎이 반대편에 놓임. 구간을 연속 Seek해 검증함.
            GameObject clipModelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ClipPath);
            GameObject modelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 회귀 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(ClipPath)
                .OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__",
                    StringComparison.Ordinal));

            var floor = new GameObject("무릎 반전 회귀 검증 바닥")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.AddComponent<BoxCollider>().size =
                new Vector3(40f, 0.1f, 40f);

            var pipelineObject = new GameObject("무릎 반전 회귀 검증")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            // 비활성으로 저장된 모델은 Animator가 본을 쓰지 않아 멈춘 자세만 검증하게 되므로 켬.
            target.SetActive(true);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            target.transform.position = Vector3.zero;
            foreach (MonoBehaviour script in
                     target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                script.enabled = false;
            }
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                animator.enabled = true;
                pipeline.targetCharacter = target;

                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback",
                    animator, clip, "runtime-motion", imported, ClipPath);
                object controller = Field(pipeline,
                    "_humanoidMotionPlaybackController");
                Assert.That((bool)Property(controller, "IsClipFootPlanActive"), Is.True,
                    "클립 전체 발 계획이 실제로 적용되어야 함");

                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform rightUpper =
                    animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform rightKnee =
                    animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform rightFoot =
                    animator.GetBoneTransform(HumanBodyBones.RightFoot);

                float worstKnee = float.MaxValue;
                int worstFrame = -1;
                for (int frame = 830; frame <= 905; frame++)
                {
                    Invoke(controller, "Seek", frame / clip.frameRate);
                    if (frame < 870) continue;
                    float knee = Vector3.SignedAngle(
                        (rightKnee.position - rightUpper.position).normalized,
                        (rightFoot.position - rightKnee.position).normalized,
                        hips.right);
                    if (knee < worstKnee)
                    {
                        worstKnee = knee;
                        worstFrame = frame;
                    }
                }
                // 회귀 시 -25~-32로 붕괴함.
                Assert.That(worstKnee, Is.GreaterThan(-1f),
                    $"f{worstFrame}에서 우측 무릎이 해부학 방향을 잃음 " +
                    $"(knee={worstKnee:F1}°) — 뒤로 꺾인 굽힘 방향이 그대로 쓰인 회귀");
            }
            finally
            {
                Object.DestroyImmediate(imported);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipelineObject);
                Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void Given_ModelWhoseClipLeavesHipsPosition_When_SeekingWithClipFootPlan_Then_PelvisDropDoesNotAccumulate()
        {
            // testPrefab은 클립이 골반 본 위치를 다시 쓰지 않아, 계획의 골반 하강을 되돌리지 않으면 평가마다 누적돼 13m 아래로 꺼졌음.
            const string shortClipPath = "Assets/Resources/Import_FBX/Snake Hip Hop Dance.fbx";
            const string hipsKeepingModelPath = "Assets/Plugins/VMDRecorderSample/Models/TestModel/testPrefab.prefab";
            GameObject clipModelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(shortClipPath);
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(hipsKeepingModelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 회귀 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(shortClipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));

            var floor = new GameObject("골반 누적 회귀 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
            var pipelineObject = new GameObject("골반 누적 회귀 검증") { hideFlags = HideFlags.HideAndDontSave };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            // 비활성으로 저장된 모델은 Animator가 본을 쓰지 않아 멈춘 자세만 검증하게 되므로 켬.
            target.SetActive(true);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            foreach (MonoBehaviour script in target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                script.enabled = false;
            }
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                animator.enabled = true;
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                float restHipsHeight = hips.position.y;
                pipeline.targetCharacter = target;

                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback", animator, clip, "runtime-motion", imported, shortClipPath);
                object controller = Field(pipeline, "_humanoidMotionPlaybackController");
                Assert.That((bool)Property(controller, "IsClipFootPlanActive"), Is.True, "클립 전체 발 계획 경로가 실제로 쓰여야 함");

                Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                float seekSeconds = 100 / clip.frameRate;
                Invoke(controller, "Seek", seekSeconds);
                Vector3 firstHips = hips.position, firstLeftFoot = leftFoot.position, firstRightFoot = rightFoot.position;
                // 골반 하강이 있는 프레임을 반드시 지나도록 클립 전체를 한 번 순회한 뒤 같은 프레임으로 돌아옴.
                int frameCount = Mathf.FloorToInt(clip.length * clip.frameRate);
                for (int frame = 0; frame <= frameCount; frame++)
                {
                    Invoke(controller, "Seek", frame / clip.frameRate);
                }
                Invoke(controller, "Seek", seekSeconds);

                Assert.That(Vector3.Distance(hips.position, firstHips), Is.LessThan(0.0001f), "클립을 순회한 뒤에도 같은 프레임의 골반 위치가 같아야 함");
                Assert.That(Vector3.Distance(leftFoot.position, firstLeftFoot), Is.LessThan(0.0001f), "클립을 순회한 뒤에도 같은 프레임의 왼발목 위치가 같아야 함");
                Assert.That(Vector3.Distance(rightFoot.position, firstRightFoot), Is.LessThan(0.0001f), "클립을 순회한 뒤에도 같은 프레임의 오른발목 위치가 같아야 함");
                Assert.That(firstHips.y, Is.EqualTo(restHipsHeight).Within(0.5f), "준비 중 전 프레임 순회가 골반을 누적해 내리면 안 됨");
            }
            finally
            {
                Object.DestroyImmediate(imported);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipelineObject);
                Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void Given_ClipFootPlan_When_EditingArmMuscleOnOneFrame_Then_PlanStaysActiveAndOtherFramesKeepLegPose()
        {
            // 프레임 편집이 하나라도 생기면 클립 전체의 발 접지가 기존 경로로 바뀌어, 팔만 고쳐도 다른 프레임의 다리가 달라졌음.
            const string shortClipPath = "Assets/Resources/Import_FBX/Snake Hip Hop Dance.fbx";
            const string modelPath = "Assets/Plugins/VMDRecorderSample/Models/TestModel/testPrefab.prefab";
            const int editedFrame = 100, otherFrame = 200;
            GameObject clipModelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(shortClipPath);
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 회귀 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(shortClipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));

            var floor = new GameObject("프레임 편집 발 계획 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
            var pipelineObject = new GameObject("프레임 편집 발 계획 검증") { hideFlags = HideFlags.HideAndDontSave };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            // 비활성으로 저장된 모델은 Animator가 본을 쓰지 않아 멈춘 자세만 검증하게 되므로 켬.
            target.SetActive(true);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            foreach (MonoBehaviour script in target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                script.enabled = false;
            }
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                animator.enabled = true;
                pipeline.targetCharacter = target;
                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback", animator, clip, "runtime-motion", imported, shortClipPath);
                object controller = Field(pipeline, "_humanoidMotionPlaybackController");
                Assert.That((bool)Property(controller, "IsClipFootPlanActive"), Is.True, "편집 전에는 클립 전체 발 계획 경로여야 함");

                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Assert.That(pipeline.TrySeekImportedMotionFrame(otherFrame), Is.True);
                Transform leftKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Vector3 hipsBefore = hips.position, leftBefore = leftFoot.position, rightBefore = rightFoot.position;
                Vector3 leftKneeBefore = leftKnee.position;
                Quaternion leftRotationBefore = leftFoot.rotation;

                string identityBeforeEdit = (string)Invoke(controller, "GetNativePoseCacheIdentity");
                Assert.That(pipeline.TrySeekImportedMotionFrame(editedFrame), Is.True);
                Vector3 editedFrameLeftBefore = leftFoot.position, editedFrameRightBefore = rightFoot.position;
                Assert.That(pipeline.TryApplyImportedMotionMuscleDelta("Left Arm Down-Up", 0.2f), Is.True, "팔 근육 편집이 적용되어야 함");

                Assert.That((bool)Property(controller, "IsClipFootPlanActive"), Is.True, "프레임 편집이 있어도 클립 전체 발 계획 경로가 유지되어야 함");
                Assert.That(Vector3.Distance(leftFoot.position, editedFrameLeftBefore), Is.LessThan(0.0001f), "팔만 고친 프레임의 왼발목 위치가 편집 전과 같아야 함");
                Assert.That(Vector3.Distance(rightFoot.position, editedFrameRightBefore), Is.LessThan(0.0001f), "팔만 고친 프레임의 오른발목 위치가 편집 전과 같아야 함");
                Assert.That(pipeline.TrySeekImportedMotionFrame(otherFrame), Is.True);
                Assert.That(Vector3.Distance(hips.position, hipsBefore), Is.LessThan(0.0001f), "편집하지 않은 프레임의 골반 위치가 편집 전과 같아야 함");
                Assert.That(Vector3.Distance(leftFoot.position, leftBefore), Is.LessThan(0.0001f), "편집하지 않은 프레임의 왼발목 위치가 편집 전과 같아야 함");
                Assert.That(Vector3.Distance(rightFoot.position, rightBefore), Is.LessThan(0.0001f), "편집하지 않은 프레임의 오른발목 위치가 편집 전과 같아야 함");
                Assert.That(Vector3.Distance(leftKnee.position, leftKneeBefore), Is.LessThan(0.0001f), "편집하지 않은 프레임의 왼무릎 위치가 편집 전과 같아야 함");
                Assert.That(Quaternion.Angle(leftFoot.rotation, leftRotationBefore), Is.LessThan(0.01f), "편집하지 않은 프레임의 왼발 회전이 편집 전과 같아야 함");

                // 계획 식별자가 편집 전후 같으므로 표면 보정 캐시 키는 편집 내용으로 갈려야 함.
                string identityAfterFirstEdit = (string)Invoke(controller, "GetNativePoseCacheIdentity");
                Assert.That(identityAfterFirstEdit, Is.Not.EqualTo(identityBeforeEdit), "편집 전후의 자세 캐시 식별자가 달라야 함");
                Assert.That(pipeline.TryApplyImportedMotionMuscleDelta("Left Arm Down-Up", 0.1f), Is.True);
                Assert.That((string)Invoke(controller, "GetNativePoseCacheIdentity"), Is.Not.EqualTo(identityAfterFirstEdit),
                    "편집 내용이 바뀌면 자세 캐시 식별자도 달라야 함");
            }
            finally
            {
                Object.DestroyImmediate(imported);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipelineObject);
                Object.DestroyImmediate(floor);
            }
        }

        // hasGround=true: 계획은 준비됐지만 하체 보정을 끈 경우. hasGround=false: 지면이 없어 계획 준비가 실패한 경우.
        [TestCase(true)]
        [TestCase(false)]
        public void Given_ClipFootPlanRequested_When_PlanCannotApply_Then_LegsStayAtUncorrectedPose(bool hasGround)
        {
            // 계획을 적용하지 못하는 동안에는 다리가 보정 전 자세 그대로여야 하체 보정 끔 화면이 원본과 같음.
            const string shortClipPath = "Assets/Resources/Import_FBX/Snake Hip Hop Dance.fbx";
            const string modelPath = "Assets/Plugins/VMDRecorderSample/Models/TestModel/testPrefab.prefab";
            const int checkedFrame = 200;
            GameObject clipModelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(shortClipPath);
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 회귀 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(shortClipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));

            // 열려 있는 씬의 바닥이 닿지 않는 먼 곳에서 실행해, 바닥 유무를 이 테스트가 정함.
            Vector3 origin = new Vector3(200f, 0f, 200f);
            var floor = new GameObject("발 계획 미적용 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            floor.transform.position = origin + new Vector3(0f, -0.05f, 0f);
            if (hasGround)
                floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
            var pipelineObject = new GameObject("발 계획 미적용 검증") { hideFlags = HideFlags.HideAndDontSave };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            // 비활성으로 저장된 모델은 Animator가 본을 쓰지 않아 멈춘 자세만 검증하게 되므로 켬.
            target.SetActive(true);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            target.transform.position = origin;
            foreach (MonoBehaviour script in target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                script.enabled = false;
            }
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                animator.enabled = true;
                pipeline.targetCharacter = target;
                if (!hasGround)
                    LogAssert.Expect(LogType.Warning, new Regex("하체 접지를 보정하지 않고 재생합니다"));
                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback", animator, clip, "runtime-motion", imported, shortClipPath);
                object controller = Field(pipeline, "_humanoidMotionPlaybackController");
                Assert.That((bool)Property(controller, "IsClipFootPlanActive"), Is.EqualTo(hasGround),
                    "지면이 있을 때만 클립 전체 발 계획이 준비되어야 함");

                Transform[] bones =
                {
                    animator.GetBoneTransform(HumanBodyBones.Hips),
                    animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg), animator.GetBoneTransform(HumanBodyBones.LeftFoot),
                    animator.GetBoneTransform(HumanBodyBones.RightLowerLeg), animator.GetBoneTransform(HumanBodyBones.RightFoot),
                };
                Assert.That(pipeline.TrySeekImportedMotionFrame(checkedFrame), Is.True);
                Vector3[] corrected = bones.Select(bone => bone.position).ToArray();
                string appliedIdentity = (string)Invoke(controller, "GetClipFootPlanCacheIdentity");
                Vector3[] uncorrected = null;
                Action capture = () => uncorrected = bones.Select(bone => bone.position).ToArray();
                Assert.That((bool)Invoke(controller, "TryCapturePoseBeforeFootStabilization", capture), Is.True);

                if (hasGround)
                {
                    float planMovement = Enumerable.Range(0, bones.Length)
                        .Max(i => Vector3.Distance(corrected[i], uncorrected[i]));
                    Assert.That(planMovement, Is.GreaterThan(0.0005f), "검증 프레임에서 계획이 다리를 실제로 옮겨야 끔 상태와 구분됨");
                    Invoke(controller, "SetGroundResponseEnabled", false);
                    Assert.That((bool)Property(controller, "IsClipFootPlanActive"), Is.False, "하체 보정을 끄면 계획을 적용하지 않아야 함");
                }
                for (int i = 0; i < bones.Length; i++)
                    Assert.That(Vector3.Distance(bones[i].position, uncorrected[i]), Is.LessThan(0.0001f),
                        bones[i].name + " 위치가 보정 전 자세와 같아야 함");
                Assert.That((string)Invoke(controller, "GetClipFootPlanCacheIdentity"), Does.Contain("clip-foot-plan:none"),
                    "계획을 적용하지 않는 동안에는 자세 캐시 키가 보정 없음으로 표시되어야 함");
                Assert.That(pipeline.ImportedMotionFootGroundingStatus, Is.EqualTo(hasGround ? "Disabled" : "NoGround"),
                    "화면에 보이는 접지 상태가 보정하지 않는 이유와 맞아야 함");

                if (hasGround)
                {
                    Invoke(controller, "SetGroundResponseEnabled", true);
                    for (int i = 0; i < bones.Length; i++)
                        Assert.That(Vector3.Distance(bones[i].position, corrected[i]), Is.LessThan(0.0001f),
                            bones[i].name + " 위치가 다시 켠 뒤 계획 적용 자세로 돌아와야 함");
                    Assert.That((string)Invoke(controller, "GetClipFootPlanCacheIdentity"), Is.EqualTo(appliedIdentity),
                        "다시 켠 뒤 자세 캐시 키가 계획 적용 때의 값으로 돌아와야 함");
                }
            }
            finally
            {
                Object.DestroyImmediate(imported);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipelineObject);
                Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void Given_HumanoidWithoutToes_When_PreparingAndSeeking_Then_PlaysUncorrectedWithoutError()
        {
            // 발가락 본은 Humanoid 선택 본이라, 없는 모델은 발 계획 없이 보정 전 자세로 재생되어야 함.
            const string shortClipPath = "Assets/Resources/Import_FBX/Snake Hip Hop Dance.fbx";
            const string modelPath = "Assets/Plugins/VMDRecorderSample/Models/TestModel/testPrefab.prefab";
            GameObject clipModelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(shortClipPath);
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 회귀 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(shortClipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));

            Vector3 origin = new Vector3(200f, 0f, 200f);
            var floor = new GameObject("발가락 없는 모델 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            floor.transform.position = origin + new Vector3(0f, -0.05f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
            var pipelineObject = new GameObject("발가락 없는 모델 검증") { hideFlags = HideFlags.HideAndDontSave };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            // 비활성으로 저장된 모델은 Animator가 본을 쓰지 않아 멈춘 자세만 검증하게 되므로 켬.
            target.SetActive(true);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            target.transform.position = origin;
            foreach (MonoBehaviour script in target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                script.enabled = false;
            }
            Avatar avatarWithoutToes = null;
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                animator.enabled = true;
                HumanDescription description = animator.avatar.humanDescription;
                description.human = description.human
                    .Where(bone => bone.humanName != "LeftToes" && bone.humanName != "RightToes").ToArray();
                // 뼈대 정의의 최상위 이름이 원본 이름이라 복제본 이름을 맞춘 뒤 Avatar를 다시 만듦.
                animator.gameObject.name = animator.avatar.humanDescription.skeleton[0].name;
                avatarWithoutToes = AvatarBuilder.BuildHumanAvatar(animator.gameObject, description);
                animator.avatar = avatarWithoutToes;
                bool hasToelessHumanoid = avatarWithoutToes.isValid && animator.isHuman &&
                    animator.GetBoneTransform(HumanBodyBones.LeftToes) == null;
                if (!hasToelessHumanoid)
                    Assert.Inconclusive("발가락 본을 뺀 Humanoid Avatar를 만들지 못해 검증할 수 없음");

                pipeline.targetCharacter = target;
                LogAssert.Expect(LogType.Warning, new Regex("하체 접지를 보정하지 않고 재생합니다"));
                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback", animator, clip, "runtime-motion", imported, shortClipPath);
                object controller = Field(pipeline, "_humanoidMotionPlaybackController");

                Assert.That((bool)Property(controller, "IsClipFootPlanActive"), Is.False, "다리 본이 모자라면 계획을 만들지 않아야 함");
                Assert.That(pipeline.ImportedMotionFootGroundingStatus, Is.EqualTo("PreparationFailed"),
                    "준비 직후 탐색·재생 전에도 실패로 표시되어야 함");
                Assert.That(pipeline.TrySeekImportedMotionFrame(200), Is.True, "계획이 없어도 프레임 탐색이 성공해야 함");
                Assert.That(pipeline.ImportedMotionFootGroundingStatus, Is.EqualTo("PreparationFailed"),
                    "지면은 있지만 계획 준비에 실패한 상태로 표시되어 화면이 경고할 수 있어야 함");
            }
            finally
            {
                Object.DestroyImmediate(imported);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipelineObject);
                Object.DestroyImmediate(floor);
                Object.DestroyImmediate(avatarWithoutToes);
            }
        }

        private static object Invoke(object target, string name,
            params object[] args) =>
            target.GetType().GetMethod(name, Flags).Invoke(target, args);

        private static object Property(object target, string name) =>
            target.GetType().GetProperty(name, Flags).GetValue(target);

        private static object Field(object target, string name) =>
            target.GetType().GetField(name, Flags).GetValue(target);
    }
}
