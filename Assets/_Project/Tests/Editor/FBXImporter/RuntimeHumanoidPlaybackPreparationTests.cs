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
    // 지면이 있는 기존 접지 경로 준비는 12,468프레임 클립에서 4분을 넘겨(실측 257초) 기본 제한 180초로는 판정 전에 실패함.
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
                // 하체 보정 스택이 런타임 준비에서도 생성됐는지 확인한다.
                Assert.That(Field(controller, "_footContactStabilizer"),
                    Is.Not.Null);
                Assert.That(Field(controller, "_groundResponse"), Is.Not.Null);
                Assert.That(Field(controller, "_footGrounding"), Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(imported);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipelineObject);
            }
        }

        [Test]
        public void Given_RuntimePlayback_When_SeekingGroundedFrame_Then_GroundingStateIsMeasured()
        {
            GameObject clipModelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ClipPath);
            GameObject modelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 런타임 접지 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(ClipPath)
                .OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__",
                    StringComparison.Ordinal));

            var floor = new GameObject("런타임 접지 검증 바닥")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            floor.transform.position = new Vector3(0f, 2.95f, 0f);
            floor.AddComponent<BoxCollider>().size =
                new Vector3(40f, 0.1f, 40f);

            var pipelineObject = new GameObject("런타임 접지 경로 검증")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            target.transform.position = new Vector3(0f, 3f, 0f);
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
                // 게이트·표면 계측은 기존 접지 경로의 기능이라 그 경로를 명시함(기본은 클립 전체 발 계획).
                pipeline.UseClipFootPlan = false;

                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback",
                    animator, clip, "runtime-motion", imported, ClipPath);
                object controller = Field(pipeline,
                    "_humanoidMotionPlaybackController");

                // 지면 반응 없이도 접지 측정 자체는 동작해야 한다 — 접촉 게이트가
                // 실제 바닥과 밑창 오차를 측정했는지 확인한다.
                Invoke(controller, "Seek", 1073f / clip.frameRate);
                object gate = Property(controller, "LastGroundingGate");
                Assert.That(gate, Is.Not.Null,
                    "런타임 경로에서 접지 게이트가 초기화되지 않음");
                Assert.That((bool)Field(gate, "measured"), Is.True,
                    "런타임 경로에서 접촉 게이트가 측정되지 않음");
                Assert.That(Property(controller, "LastGroundingStatus")
                        .ToString(), Is.Not.EqualTo("Skipped"),
                    "접지 보정이 건너뛰어지면 빌드 접지가 무보정과 같아짐");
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
        public void Given_GoalDrive_When_SeekingGroundedFrame_Then_SurfaceCaptureIsMeasured()
        {
            GameObject clipModelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ClipPath);
            GameObject modelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 goal 경로 계측 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(ClipPath)
                .OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__",
                    StringComparison.Ordinal));

            var floor = new GameObject("goal 경로 접지 검증 바닥")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            floor.transform.position = new Vector3(0f, 2.95f, 0f);
            floor.AddComponent<BoxCollider>().size =
                new Vector3(40f, 0.1f, 40f);

            var pipelineObject = new GameObject("goal 경로 표면 계측 검증")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            target.transform.position = new Vector3(0f, 3f, 0f);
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
                // 게이트·표면 계측은 기존 접지 경로의 기능이라 그 경로를 명시함(기본은 클립 전체 발 계획).
                pipeline.UseClipFootPlan = false;

                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback",
                    animator, clip, "runtime-motion", imported, ClipPath);
                object controller = Field(pipeline,
                    "_humanoidMotionPlaybackController");

                Invoke(controller, "SetIkGoalFootDrive", true, 1f);
                Assert.That((bool)Property(controller, "IsIkGoalFootDriveActive"),
                    Is.True, "런타임 준비 경로에서 goal 드라이버가 초기화되어야 함");

                Invoke(controller, "Seek", 1073f / clip.frameRate);
                // goal 경로는 gate 평가를 생략하지만 표면 계측은 측정형 상태가 필요함 —
                // Unavailable이면 풀클립 캡처가 첫 프레임에서 실패함.
                string status = Property(controller, "LastGroundingStatus").ToString();
                Assert.That(status, Is.Not.EqualTo("Unavailable")
                    .And.Not.EqualTo("Disabled"),
                    $"goal 경로 접지 상태가 측정형이 아님: {status}");
                // 드라이버 주장 프레임은 ik_goal_drive, 기권 프레임은 alpha=0과 같은
                // gate 경로가 실행됨 — 어느 쪽이든 표면 계측이 프레임별로 갱신되어야 함.
                string stage = (string)Field(Property(controller, "LastGroundingGate"),
                    "evaluation_stage");
                Assert.That(stage, Is.Not.Null.And.Not.EqualTo("unavailable"),
                    $"goal 경로 평가 단계가 알 수 없는 값: {stage}");
                // gate 진단 열은 기권 프레임의 gate 적용에서만 채워져야 함 —
                // 주장 프레임(ik_goal_*)에서 measured가 켜지면 게이트가 다시 켜진 회귀임.
                Assert.That(Field(Property(controller, "LastGroundingGate"),
                        "measured"), Is.EqualTo(stage == "gate"));
                object[] surface = { null, null };
                Assert.That((bool)Invoke(controller, "TryCaptureCurrentFootSurface",
                        surface), Is.True,
                    "goal 경로에서 접지 표면을 측정하지 못함");
                // 스냅샷이 마지막 gate 평가(프레임 0)나 초기값을 재사용하지 않고
                // 현재 프레임의 지면·지지 가중치를 담아야 함 — 1073은 왼발 지지 구간.
                object leftSurface = surface[0];
                Assert.That((bool)Field(leftSurface, "has_ground"), Is.True,
                    "현재 자세 아래의 지면을 프레임별로 다시 평가해야 함");
                Assert.That((string)Field(leftSurface, "support_role"),
                    Is.Not.EqualTo("released"),
                    "지지 가중치가 프레임 0의 초기값으로 고정되어서는 안 됨");
                // 발별 진단도 goal 평가 결과를 담아야 함 — 이전에는 null로 남았음.
                Assert.That(Field(Property(controller, "LastGroundingGate"),
                        "left"), Is.Not.Null,
                    "goal 경로 표면 진단이 비어 있음");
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
        public void Given_GoalDrive_When_SeekingAcrossFrames_Then_SurfaceSnapshotFollowsCurrentFrame()
        {
            GameObject clipModelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ClipPath);
            GameObject modelAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (clipModelAsset == null || modelAsset == null)
            {
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 goal 경로 스냅샷 갱신 검증을 생략함");
            }
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(ClipPath)
                .OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__",
                    StringComparison.Ordinal));

            var floor = new GameObject("goal 스냅샷 갱신 검증 바닥")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            floor.transform.position = new Vector3(0f, 2.95f, 0f);
            floor.AddComponent<BoxCollider>().size =
                new Vector3(40f, 0.1f, 40f);

            var pipelineObject = new GameObject("goal 스냅샷 갱신 검증")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
            GameObject target = Object.Instantiate(modelAsset);
            GameObject imported = Object.Instantiate(clipModelAsset);
            target.hideFlags = HideFlags.HideAndDontSave;
            imported.hideFlags = HideFlags.HideAndDontSave;
            target.transform.position = new Vector3(0f, 3f, 0f);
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
                // 게이트·표면 계측은 기존 접지 경로의 기능이라 그 경로를 명시함(기본은 클립 전체 발 계획).
                pipeline.UseClipFootPlan = false;

                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback",
                    animator, clip, "runtime-motion", imported, ClipPath);
                object controller = Field(pipeline,
                    "_humanoidMotionPlaybackController");
                Invoke(controller, "SetIkGoalFootDrive", true, 1f);

                object[] surface = { null, null };
                Invoke(controller, "Seek", 1073f / clip.frameRate);
                Assert.That((bool)Invoke(controller, "TryCaptureCurrentFootSurface",
                    surface), Is.True);
                string pinnedRole = (string)Field(surface[0], "support_role");
                float pinnedRear = (float)Field(surface[0], "rear_weight");
                float pinnedFront = (float)Field(surface[0], "front_weight");
                Assert.That(pinnedRole, Is.Not.EqualTo("released"),
                    "지지 구간 스냅샷이 프레임별 평가를 반영해야 함");

                // 프레임 0은 지지 가중치가 없어 released여야 함 — alpha=1 풀클립 런에서
                // 관측된 상수 released는 이 프레임의 gate 평가 잔여였음.
                Invoke(controller, "Seek", 0f);
                Assert.That((bool)Invoke(controller, "TryCaptureCurrentFootSurface",
                    surface), Is.True);
                Assert.That((string)Field(surface[0], "support_role"),
                    Is.EqualTo("released"),
                    "스냅샷이 직전 프레임 값을 재사용하면 역할이 갱신되지 않음");

                // 같은 프레임의 지지 계획은 경로와 무관하게 동일해야 함 — goal 경로도
                // 프레임별 평가를 수행함을 gate 결과와 교차 검증.
                Invoke(controller, "SetIkGoalFootDrive", false, 0f);
                Invoke(controller, "Seek", 1073f / clip.frameRate);
                Assert.That((bool)Invoke(controller, "TryCaptureCurrentFootSurface",
                    surface), Is.True);
                Assert.That((string)Field(surface[0], "support_role"),
                    Is.EqualTo(pinnedRole));
                Assert.That((float)Field(surface[0], "rear_weight"),
                    Is.EqualTo(pinnedRear).Within(0.0001f));
                Assert.That((float)Field(surface[0], "front_weight"),
                    Is.EqualTo(pinnedFront).Within(0.0001f));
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

        // 기본 경로(클립 전체 발 계획)와 롤백용 기존 접지 경로 모두 같은 구간에서 무릎 방향을 지켜야 함.
        [TestCase(true)]
        [TestCase(false)]
        public void Given_GoalDrive_When_SeekingAcrossBendMarginSpan_Then_RightKneeKeepsForwardSide(bool useClipFootPlan)
        {
            // Phase 6 회귀 — 원시 자세의 부호반전 굽힘 법선이 goal 경로의 지면
            // 상승 IK에 전달되면 발 하단 상승 시 무릎이 반대편에 배치된다.
            // f878-894에서 +25→-25로 미러됐던 구간을 연속 Seek해 검증한다.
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
                pipeline.UseClipFootPlan = useClipFootPlan;

                Invoke(pipeline, "PrepareRuntimeHumanoidPlayback",
                    animator, clip, "runtime-motion", imported, ClipPath);
                object controller = Field(pipeline,
                    "_humanoidMotionPlaybackController");
                Invoke(controller, "SetGroundResponseEnabled", true);
                Invoke(controller, "SetIkGoalFootDrive", true, 1f);
                Assert.That((bool)Property(controller, "IsClipFootPlanActive"),
                    Is.EqualTo(useClipFootPlan), "검증하려는 접지 경로가 실제로 쓰여야 함");

                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform rightUpper =
                    animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform rightKnee =
                    animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform rightFoot =
                    animator.GetBoneTransform(HumanBodyBones.RightFoot);

                // weight 감쇠 이력이 반전을 유발하므로 pin 해제 전부터 연속 Seek.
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
                // 회귀 시 -25~-32로 붕괴 — alpha=0은 같은 구간에서 +15~+41임.
                Assert.That(worstKnee, Is.GreaterThan(-1f),
                    $"f{worstFrame}에서 우측 무릎이 해부학 방향을 잃음 " +
                    $"(knee={worstKnee:F1}°) — 지면 상승 IK에 부호반전된 " +
                    $"굽힘 법선이 전달된 회귀");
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
                pipeline.UseClipFootPlan = true;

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
                pipeline.UseClipFootPlan = true;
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
            // 계획을 적용하지 못하면 기존 접지 계층(접촉 안정기 등)이 대신 돌아, 하체 보정 끔 화면이 보정 전 자세가 아니었음.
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
                pipeline.UseClipFootPlan = true;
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

        private static object Invoke(object target, string name,
            params object[] args) =>
            target.GetType().GetMethod(name, Flags).Invoke(target, args);

        private static object Property(object target, string name) =>
            target.GetType().GetProperty(name, Flags).GetValue(target);

        private static object Field(object target, string name) =>
            target.GetType().GetField(name, Flags).GetValue(target);
    }
}
