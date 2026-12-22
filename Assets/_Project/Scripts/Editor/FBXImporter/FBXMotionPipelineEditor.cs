using System;
using System.IO;
using FbxMotion.Settings;
using FbxMotion.EditorTools;
using UnityEditor;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    [CustomEditor(typeof(FBXMotionPipeline))]
    public class FBXMotionPipelineEditor : UnityEditor.Editor
    {
        private const string EditorPrefsPrefix = "MemberHan.FBXImporter.FBXMotionPipelineEditor";

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawRequiredSettings();
            DrawImportSettings();
            DrawRetargetSettings();
            DrawRetargetGuardSettings();
            DrawIdlePoseGuardSettings();
            DrawRecordingSettings();
            DrawFinalTuningSettings();
            DrawHandCorrectionSettings();
            DrawDebugSettings();

            serializedObject.ApplyModifiedProperties();
        }

        private void DrawRequiredSettings()
        {
            bool expanded = DrawFoldout("Required", "필수 설정");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_targetCharacter", "대상 캐릭터", showWarningOnNull: true);
            DrawRequiredSettingsValidation();

            EndFoldout(true);
        }

        private void DrawRequiredSettingsValidation()
        {
            if (target is FBXMotionPipeline pipeline && !pipeline.gameObject.activeInHierarchy)
            {
                EditorGUILayout.HelpBox(
                    "FBXMotionPipeline GameObject가 비활성 상태입니다. FBX 임포트와 녹화를 사용하려면 활성화해야 합니다.",
                    MessageType.Error);
            }

            SerializedProperty targetProperty = serializedObject.FindProperty("_targetCharacter");
            if (targetProperty?.objectReferenceValue is not GameObject targetCharacter)
            {
                EditorGUILayout.HelpBox("대상 캐릭터를 연결해야 FBX 리타게팅과 녹화를 실행할 수 있습니다.", MessageType.Error);
                return;
            }

            Animator animator = targetCharacter.GetComponent<Animator>();
            if (animator == null)
            {
                EditorGUILayout.HelpBox("대상 캐릭터 루트에 Animator가 필요합니다.", MessageType.Error);
                return;
            }

            if (animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman)
            {
                EditorGUILayout.HelpBox("대상 캐릭터에 유효한 Humanoid Avatar를 연결해야 합니다.", MessageType.Error);
            }
        }

        private void DrawImportSettings()
        {
            bool expanded = DrawFoldout("Import", "FBX 임포트");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_shouldSaveToImportFolder", "Import_FBX 폴더에 저장", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_shouldSaveToImportFolder"))
            {
                EditorGUILayout.HelpBox(
                    "Editor에서는 Assets/Resources/Import_FBX에 복사하고, 빌드에서는 persistentDataPath 아래 Import_FBX를 사용합니다.",
                    MessageType.Info);
            }

            EndFoldout(true);
        }

        private void DrawRetargetSettings()
        {
            bool expanded = DrawFoldout("Retarget", "대상 / Ghost Retargeting");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_showGhostModel", "Ghost 모델 표시", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_showGhostSkeletonWhenNoRenderers", "Renderer 없는 Ghost skeleton 표시", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_showGhostModel"))
            {
                EditorGUILayout.HelpBox("디버그용 표시입니다. 녹화 기준을 확인한 뒤에는 꺼두는 편이 좋습니다.", MessageType.Info);
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_shouldUseLegacyPoseSpaceFacingCorrection", "Legacy PoseSpace 방향 보정", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_shouldUseLegacyPoseSpaceFacingCorrection"))
            {
                EditorGUILayout.HelpBox(
                    "이전 수동 프로젝트와 같은 180도 방향 보정입니다. 현재 자동 경로의 카메라 정면 기준을 깨뜨릴 수 있어 비교/롤백용으로만 사용합니다.",
                    MessageType.Warning);
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_shouldPreserveFbxRootRotation", "FBX Root 회전 보존", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_shouldPreserveFbxRootRotation"))
            {
                EditorGUILayout.HelpBox("자동 경로가 Sub_Manual 직접 Animator 재생처럼 FBX body/root yaw를 그대로 따릅니다.", MessageType.Info);
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_shouldUseEditorHumanoidClipMuscleReference", "Editor Humanoid Muscle 기준 사용", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_shouldUseEditorHumanoidClipMuscleReference"))
            {
                EditorGUILayout.HelpBox(
                    "Editor 자동 경로에서는 Unity가 FBX에서 임포트한 Humanoid muscle curve를 기준으로 사용합니다. Runtime Assimp Ghost의 회전 curve가 수동 기준과 다르게 해석될 때 팔/상체 포즈 차이를 줄이는 경로입니다.",
                    MessageType.Info);

                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_shouldUseEditorHumanoidRootTranslationReference", "Editor Humanoid RootT 이동 기준 사용", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_shouldUseManualAnimatorFingerPoseReference", "수동 Animator 손가락 기준 사용", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_shouldUseManualAnimatorBodyRotationReference", "수동 Animator bodyRotation 기준 사용", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_shouldUseManualAnimatorHipsLocalPositionReference", "수동 Animator Hips localPosition 기준 사용", showWarningOnNull: true);
                if (EditorDrawUtility.GetBool(serializedObject, "_shouldUseManualAnimatorHipsLocalPositionReference"))
                {
                    EditorGUILayout.HelpBox(
                        "Sub_Manual/testPrefab Animator의 Hips localPosition 경로를 자동 경로 target Hips에 선택 적용합니다. visual_body_arc_jitter A/B 검증 전용으로 사용합니다.",
                        MessageType.Info);
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorHipsLocalPositionWeight", "Hips localPosition 보정 강도", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorHipsLocalPositionMaxOffset", "Hips localPosition 최대 보정", showWarningOnNull: true);
                }
                EditorDrawUtility.DrawProperty(serializedObject, "_shouldUseManualAnimatorFootLocalRotationReference", "Lower-body localRotation runtime reference", showWarningOnNull: true);
                if (EditorDrawUtility.GetBool(serializedObject, "_shouldUseManualAnimatorFootLocalRotationReference"))
                {
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorFootLocalRotationReferenceWeight", "Lower-body localRotation reference weight", showWarningOnNull: true);
                }
                EditorDrawUtility.DrawProperty(serializedObject, "_shouldUseManualAnimatorLowerBodySegmentDirectionReference", "Lower-body segment direction runtime reference", showWarningOnNull: true);
                if (EditorDrawUtility.GetBool(serializedObject, "_shouldUseManualAnimatorLowerBodySegmentDirectionReference"))
                {
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorLowerBodySegmentDirectionReferenceWeight", "Lower-body segment direction weight", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorLowerBodySegmentDirectionReferenceMaxAngle", "Lower-body segment direction max angle", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_shouldDisableManualAnimatorUpperLegToLowerLegSegmentDirectionReference", "Disable UpperLegToLowerLeg segment direction", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorUpperLegToLowerLegSegmentDirectionReferenceMaxAngle", "UpperLegToLowerLeg segment direction max angle override", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_shouldDisableManualAnimatorLowerLegToFootSegmentDirectionReference", "Disable LowerLegToFoot segment direction", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorLowerLegToFootSegmentDirectionReferenceMaxAngle", "LowerLegToFoot segment direction max angle override", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_shouldDisableManualAnimatorFootToToesSegmentDirectionReference", "Disable FootToToes segment direction", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorFootToToesSegmentDirectionReferenceMaxAngle", "FootToToes segment direction max angle override", showWarningOnNull: true);
                }
                EditorDrawUtility.DrawProperty(serializedObject, "_useManualAnimatorBipedIkFootPositionReference", "BipedIK foot position runtime reference", showWarningOnNull: true);
                if (EditorDrawUtility.GetBool(serializedObject, "_useManualAnimatorBipedIkFootPositionReference"))
                {
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorBipedIkFootPositionReferenceWeight", "BipedIK foot position reference weight", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorBipedIkFootPositionReferenceMaxOffset", "BipedIK foot position max offset", showWarningOnNull: true);
                }
                if (EditorDrawUtility.GetBool(serializedObject, "_shouldUseManualAnimatorFingerPoseReference"))
                {
                    EditorGUILayout.HelpBox(
                        "손가락은 Sub_Manual/testPrefab Animator가 같은 FBX clip을 평가한 HumanPose 값을 기준으로 덮어씁니다. 비워두면 기본 testPrefab과 TestAnimator1_Manual을 자동으로 찾습니다.",
                        MessageType.Info);
                    EditorDrawUtility.DrawProperty(serializedObject, "_useManualAnimatorThumbLocalRotationReference", "엄지 localRotation도 수동 기준 적용", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_useManualAnimatorHandLocalRotationReference", "손목 localRotation도 수동 기준 적용", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_useManualAnimatorThumbSegmentDirectionReference", "엄지 세그먼트 방향도 수동 기준 적용", showWarningOnNull: true);
                    if (EditorDrawUtility.GetBool(serializedObject, "_useManualAnimatorThumbSegmentDirectionReference"))
                    {
                        EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorThumbSegmentDirectionWeight", "엄지 세그먼트 방향 보정 강도", showWarningOnNull: true);
                    }
                    EditorDrawUtility.DrawProperty(serializedObject, "_useManualAnimatorThumbHandDirectionReference", "엄지 시작 방향도 수동 기준 적용", showWarningOnNull: true);
                    if (EditorDrawUtility.GetBool(serializedObject, "_useManualAnimatorThumbHandDirectionReference"))
                    {
                        EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorThumbHandDirectionWeight", "엄지 시작 방향 보정 강도", showWarningOnNull: true);
                    }
                    EditorDrawUtility.DrawProperty(serializedObject, "_useManualAnimatorHandPalmFrameReference", "손바닥 프레임도 수동 기준 적용", showWarningOnNull: true);
                    if (EditorDrawUtility.GetBool(serializedObject, "_useManualAnimatorHandPalmFrameReference"))
                    {
                        EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorHandPalmFrameWeight", "손바닥 프레임 보정 강도", showWarningOnNull: true);
                    }
                    EditorDrawUtility.DrawProperty(serializedObject, "_useManualAnimatorThumbBasePositionReference", "엄지 시작 위치도 수동 기준 적용", showWarningOnNull: true);
                    if (EditorDrawUtility.GetBool(serializedObject, "_useManualAnimatorThumbBasePositionReference"))
                    {
                        EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorThumbBasePositionWeight", "엄지 시작 위치 보정 강도", showWarningOnNull: true);
                        EditorDrawUtility.DrawProperty(serializedObject, "_manualAnimatorThumbBasePositionMaxOffset", "엄지 시작 위치 최대 보정", showWarningOnNull: true);
                    }
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualFingerReferencePrefab", "손가락 기준 프리팹", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_manualFingerReferenceController", "손가락 기준 컨트롤러", showWarningOnNull: true);
                }
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_disableMmdShoulderPostPoseDuringRetarget", "Retarget 중 MMD 어깨 PPH 끄기", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_disableMmdShoulderPostPoseDuringRetarget"))
            {
                EditorGUILayout.HelpBox(
                    "Retarget/녹화 중 MMD4Mecanim 어깨 Post Pose 보정을 일시적으로 꺼서 FBX 팔 회전과 중복 적용되는 상황을 줄입니다.",
                    MessageType.Info);
            }

            EndFoldout(true);
        }

        private void DrawRetargetGuardSettings()
        {
            bool expanded = DrawFoldout("RetargetGuard", "Retarget 안전장치");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_clampRetargetMusclesToHumanRange", "Muscle 기본 범위 제한", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_shouldLockTargetHumanoidBonePositions", "Humanoid 본 길이 잠금", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_lockTargetLimbChildLocalPositions", "Limb 보조본 위치 잠금", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_lockTargetLimbChildLocalRotations", "Limb 보조본 회전 잠금", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_attachTargetArmDeformationGuard", "Target 팔 변형 가드 자동 부착", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_attachTargetArmDeformationGuard"))
            {
                EditorGUILayout.HelpBox("Retarget 외의 YYB 직접 재생 경로에도 붙일 수 있는 HumanoidArmDeformationGuard와 같은 규칙을 자동 경로 Target에 적용합니다.", MessageType.Info);
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_targetGuardClampAnatomicalArmMuscles", "Target 가드 Muscle 제한", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_targetGuardClampArmStretchMuscles", "Target 가드 Stretch 제한", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logArmDeformationGuardCorrections", "가드 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(6f);
            EditorDrawUtility.DrawProperty(serializedObject, "_enableAnimationRiggingArmTwistCorrection", "Animation Rigging 팔 Twist 보정", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableAnimationRiggingArmTwistCorrection"))
            {
                EditorGUILayout.HelpBox("고스트 리타게팅 결과 위에 YYB 팔 twist 보조본만 보정합니다. 기존 Limb 보조본 회전 잠금은 rig가 제어하는 twist 본을 예외 처리합니다.", MessageType.Info);
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_AnimationRiggingArmTwistRigWeight", "전체 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_AnimationRiggingUpperArmTwistWeight", "상완 Twist 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_AnimationRiggingForearmTwistWeight", "전완 Twist 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logAnimationRiggingArmTwistCorrection", "Rigging 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_enableYybArmDirectionRetargetCorrection", "YYB 팔 방향 Retarget 보정", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableYybArmDirectionRetargetCorrection"))
            {
                EditorGUILayout.HelpBox(
                    "실험 옵션입니다. 일부 정상 프레임까지 크게 바꿀 수 있어 기본값은 끕니다. 켤 때는 반드시 Sub_Manual/testPrefab 기준과 같은 시간대 스크린샷을 비교하세요.",
                    MessageType.Warning);
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmDirectionUpperArmWeight", "상완 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmDirectionForearmWeight", "전완 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmDirectionUpperArmMaxDegrees", "상완 최대 각도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmDirectionForearmMaxDegrees", "전완 최대 각도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmDirectionLeftSideWeightScale", "왼쪽 팔 영향도 배율", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmDirectionRightSideWeightScale", "오른쪽 팔 영향도 배율", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logYybArmDirectionRetargetCorrection", "팔 방향 보정 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_enableYybArmVisualTwistCorrection", "YYB 팔 시각 Twist 보정", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableYybArmVisualTwistCorrection"))
            {
                EditorGUILayout.HelpBox(
                    "Animation Rigging 없이 전완-손목 회전 변화를 YYB 팔/소매 보조본에 직접 분배합니다. 빨간 박스처럼 소매가 얇게 찌그러지는 시각 변형을 줄이기 위한 보정입니다.",
                    MessageType.Info);
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmVisualUpperArmInfluence", "상완 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmVisualForearmInfluence", "전완/손목 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmVisualUpperArmMaxDegrees", "상완 최대 각도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmVisualForearmMaxDegrees", "전완/손목 최대 각도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logYybArmVisualTwistCorrection", "시각 보정 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_enableYybArmSwingLimitCorrection", "YYB 상완 하강 제한", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableYybArmSwingLimitCorrection"))
            {
                EditorGUILayout.HelpBox(
                    "손이 완전히 아래로 내려간 자연 포즈는 제외하고, 소매가 어깨 아래로 말려 내려오는 상완 방향만 제한합니다.",
                    MessageType.Info);
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingLimitWeight", "보정 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingMaxDownDot", "상완 하강 허용치", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingMinHandHorizontalRatio", "손 수평 거리 최소값", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingMaxHandBelowShoulderRatio", "자연 하강 제외 기준", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingHorizontalReachLimitWeight", "수평 reach 제한 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingMaxHandHorizontalReachRatio", "손 수평 reach 최대값", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingRaisedPoseHorizontalReachLimitWeight", "Raised pose reach 제한 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingRaisedPoseMinUpperArmDownDot", "Raised pose 최소 하강 dot", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingRaisedPoseMaxHandBelowShoulderRatio", "Raised pose 아래 위치 제외 기준", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSwingRaisedPoseMaxHandHorizontalReachRatio", "Raised pose 수평 reach 최대값", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logYybArmSwingLimitCorrection", "상완 하강 제한 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_enableYybArmSleeveAnchorCorrection", "YYB 소매 Anchor 보정", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableYybArmSleeveAnchorCorrection"))
            {
                EditorGUILayout.HelpBox(
                    "상완 회전을 YYB 소매/어깨 캡 보조본에 제한적으로 전달해 어깨 부근 소매가 따로 무너지는 현상을 줄입니다.",
                    MessageType.Info);
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSleeveAnchorInfluence", "소매 상단 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmShoulderCapAnchorInfluence", "어깨 캡 영향도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_YybArmSleeveAnchorMaxDegrees", "최대 따라가기 각도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logYybArmSleeveAnchorCorrection", "소매 Anchor 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            if (EditorDrawUtility.GetBool(serializedObject, "_shouldLockTargetHumanoidBonePositions"))
            {
                EditorGUILayout.HelpBox("SetHumanPose 이후 팔/다리 본 localPosition을 초기값으로 복구해 모델이 길게 늘어나거나 가늘어지는 변형을 막습니다.", MessageType.Info);
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_enableAnatomicalArmGuard", "팔 해부학적 안전장치", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableAnatomicalArmGuard"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_ArmStretchMuscleLimit", "팔 Stretch 허용치", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_clampRetargetArmStretchMuscles", "Retarget 팔꿈치 Stretch 제한", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_UpperArmTwistMuscleLimit", "상완 Twist 허용치", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_LowerArmTwistMuscleLimit", "전완 Twist 허용치", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EndFoldout(true);
        }

        private void DrawIdlePoseGuardSettings()
        {
            bool expanded = DrawFoldout("IdlePoseGuard", "대기 자세 보호");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorGUILayout.HelpBox("Target Idle Pose Guard 설정은 TargetIdlePoseGuard 컴포넌트에서 직접 편집합니다.", MessageType.Info);

            EndFoldout(true);
        }

        private void DrawRecordingSettings()
        {
            bool expanded = DrawFoldout("Recording", "녹화");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawSection("영상 녹화 (녹화 버튼)");
            EditorGUILayout.HelpBox("UI를 제외하고 MainCamera 화면만 영상으로 저장합니다.", MessageType.None);
            DrawFolderProperty("_motionVideoOutputFolder", "영상 저장 폴더", "영상 저장 폴더 선택");
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoFormat", "영상 파일 형식", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_alphaRecordingHiddenObjects", "MOV/WebM 녹화 시 숨길 오브젝트", showWarningOnNull: false);
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoFrameRate", "영상 FPS", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoResolution", "영상 해상도", showWarningOnNull: true);
            EditorGUILayout.HelpBox(
                "영상 FPS가 높을수록 녹화 중 재생이 느려 보입니다. 프레임마다 정확한 시각을 기록하는 모드라 출력 영상의 길이와 속도는 그대로입니다.",
                MessageType.None);
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoSkipLeadingStill", "선두 정지(준비) 구간 건너뛰기", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoRangeEnabled", "구간 녹화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_motionVideoRangeEnabled"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoRangeStartFrame", "시작 프레임(포함)", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoRangeEndFrame", "종료 프레임(포함, 0=끝)", showWarningOnNull: true);
                EditorGUILayout.HelpBox(
                    "프레임 번호는 영상 FPS가 아니라 모션 클립의 FPS 기준 0부터 시작입니다. 시작·종료 프레임 모두 영상에 포함됩니다.",
                    MessageType.None);
                EditorGUI.indentLevel--;
            }
            EditorDrawUtility.DrawProperty(serializedObject, "_clampRetargetVisualClipStep", "Ghost clip time step 제한", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_clampRetargetVisualClipStep"))
            {
                EditorGUILayout.HelpBox("이 옵션은 테스트 전용입니다. 실제 clip time을 제한하므로 프레임 드랍 때 재생이 느려질 수 있습니다.", MessageType.Warning);
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_RetargetVisualClipFrameRate", "시각 재생 기준 FPS", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_smoothRetargetPoseOnVisualStepSpike", "pose spike smoothing", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_smoothRetargetPoseOnVisualStepSpike"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_RetargetPoseVisualSpikeCurrentWeight", "현재 pose 반영 비율", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_RetargetPoseVisualMuscleDeltaThreshold", "muscle delta 기준", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EndFoldout(true);
        }

        private void DrawFinalTuningSettings()
        {
            bool expanded = DrawFoldout("FinalTuning", "최종 튜닝");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_HeightOffset", "높이 보정", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_MovementScaleMultiplier", "보폭 비율", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_clampRetargetRootDeltaSpikes", "Root 순간이동 방지", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_clampRetargetRootDeltaSpikes"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_MaxRetargetRootDeltaPerFrame", "프레임당 Root 이동 제한", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logRetargetRootDeltaSpikes", "Root 튐 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_smoothRetargetGrounding", "접지 보정 안정화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_smoothRetargetGrounding"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_MaxGroundingVerticalStepPerFrame", "프레임당 접지 보정 제한", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_GroundingSmoothing", "접지 보정 반영 비율", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_GroundingDeadZone", "접지 보정 데드존", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_FreezeRootYAfterInitialGrounding", "초기 접지 뒤 root Y 고정", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_rejectRendererGroundingOutliers", "renderer 접지 outlier 제외", showWarningOnNull: true);
                if (EditorDrawUtility.GetBool(serializedObject, "_rejectRendererGroundingOutliers"))
                {
                    EditorGUI.indentLevel++;
                    EditorDrawUtility.DrawProperty(serializedObject, "_MaxRendererFootGroundingSeparation", "renderer-foot 허용 거리", showWarningOnNull: true);
                    EditorGUI.indentLevel--;
                }
                EditorDrawUtility.DrawProperty(serializedObject, "_smoothLateVisualGroundingCorrection", "최종 접지 미세 떨림 완화", showWarningOnNull: true);
                if (EditorDrawUtility.GetBool(serializedObject, "_smoothLateVisualGroundingCorrection"))
                {
                    EditorGUI.indentLevel++;
                    EditorDrawUtility.DrawProperty(serializedObject, "_LateVisualGroundingSnapThreshold", "큰 오차 즉시 보정 기준", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_LateVisualGroundingSmoothing", "최종 접지 smoothing", showWarningOnNull: true);
                    EditorDrawUtility.DrawProperty(serializedObject, "_MaxLateVisualGroundingStepPerFrame", "최종 접지 프레임당 제한", showWarningOnNull: true);
                    EditorGUI.indentLevel--;
                }
                EditorGUI.indentLevel--;
            }

            EndFoldout(true);
        }

        private void DrawHandCorrectionSettings()
        {
            bool expanded = DrawFoldout("HandCorrection", "손가락 / 엄지 보정");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorGUILayout.LabelField("Golden Hand", EditorStyles.boldLabel);
            EditorDrawUtility.DrawProperty(serializedObject, "_FingerStretchScale", "손가락 굽힘 스케일", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_FingerSpreadScale", "손가락 벌림 스케일", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_ThumbStretchScale", "엄지 굽힘 스케일", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_ThumbSpreadScale", "엄지 벌림 스케일", showWarningOnNull: true);

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("엄지 해부학적 제한", EditorStyles.boldLabel);
            EditorDrawUtility.DrawProperty(serializedObject, "_enableThumbAnatomicalGuard", "엄지 해부학적 안전장치", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableThumbAnatomicalGuard"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbStretchMin", "엄지 굽힘 최소", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbStretchMax", "엄지 굽힘 최대", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbSpreadMin", "엄지 벌림 최소", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbSpreadMax", "엄지 벌림 최대", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_preserveManualFingerReferenceThumbMuscles", "Manual 기준 엄지 muscle 보존", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logThumbAnatomicalGuardCorrections", "엄지 가드 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_enableThumbLocalRotationGuard", "엄지 본 회전 안전장치", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableThumbLocalRotationGuard"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_disableThumbLocalRotationGuardWithManualFingerReference", "Manual 기준 사용 시 localRotation 가드 끄기", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbProximalMaxLocalAngle", "엄지 첫 관절 허용각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbIntermediateMaxLocalAngle", "엄지 둘째 관절 허용각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbDistalMaxLocalAngle", "엄지 끝 관절 허용각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logThumbLocalRotationGuardCorrections", "엄지 본 회전 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("엄지 Offset", EditorStyles.boldLabel);
            EditorDrawUtility.DrawProperty(serializedObject, "_ThumbRotationOffset", "엄지 회전 Offset", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_mirrorRightThumbRotationOffset", "오른손 Offset Mirror", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_LeftThumbRotationOffset", "왼손 추가 회전 Offset", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_RightThumbRotationOffset", "오른손 추가 회전 Offset", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_useDefaultThumbStretchOffsetWhenUnset", "0값이면 기본 굽힘 Offset 사용", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_ThumbStretchOffset", "엄지 굽힘 Muscle Offset", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_syncDetachedThumbBaseHelpers", "Thumb0 보조본 회전 동기화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_syncDetachedThumbBaseHelpers"))
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.HelpBox("YYB는 실제 엄지 구동본과 스킨용 Thumb0 보조본이 분리되어 있어, 위치를 완전히 고정하면 엄지 뿌리가 탈골처럼 보일 수 있습니다. 기본값은 제한 추종입니다.", MessageType.Info);
                EditorDrawUtility.DrawProperty(serializedObject, "_detachedThumbBaseHelperSyncWeight", "Thumb0 보조본 동기화 비율", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_detachedThumbBaseHelperMaxLocalAngle", "Thumb0 보조본 최대 회전각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_syncDetachedThumbBaseHelperPositions", "Thumb0 보조본 위치 동기화", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }
            EditorDrawUtility.DrawProperty(serializedObject, "_stabilizeDetachedThumbBasePalm", "손꿈치 Thumb0 안정화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_stabilizeDetachedThumbBasePalm"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_detachedThumbBasePalmStabilizeWeight", "손꿈치 안정화 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_detachedThumbBasePalmMaxLocalAngle", "손꿈치 허용 회전각", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_stabilizeThumbWebbingCrease", "엄지 웹빙 라인 안정화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_stabilizeThumbWebbingCrease"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_thumbWebbingCreaseStabilizeWeight", "웹빙 안정화 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_thumbWebbingCreaseMaxLocalAngle", "웹빙 허용 회전각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_thumbWebbingCreaseMaxPositionOffset", "웹빙 허용 위치 이동", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_enableThumbVisualLengthGuard", "엄지 시각 길이 보정", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableThumbVisualLengthGuard"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbProjectionMinPalmNormal", "엄지 손바닥 앞쪽 최소 성분", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbProjectionMaxPalmNormal", "엄지 손바닥 돌출 허용치", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbProjectionGuardWeight", "엄지 돌출 보정 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbIndexMaxSpreadAngle", "엄지-검지 최대 벌어짐", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbIndexSpreadGuardWeight", "엄지 벌어짐 보정 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbMaxSegmentBendAngle", "엄지 마디 최대 굽힘각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbSegmentStraightenWeight", "엄지 마디 펴기 강도", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(6f);
            EditorDrawUtility.DrawProperty(serializedObject, "_EnableSmartCurve", "손가락 Smart Curve", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_EnableSmartCurve"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_SmartCurveStrength", "손가락 감쇠 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_StretchThreshold", "굽힘 임계값", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_EnableThumbSmartCurve", "엄지 Smart Curve", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_EnableThumbSmartCurve"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbSmartCurveStrength", "엄지 감쇠 강도", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EndFoldout(true);
        }

        private void DrawDebugSettings()
        {
            bool expanded = DrawFoldout("Debug", "디버그");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_showBoneMappingLog", "본 매핑 로그", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_showRuntimeAnimationLog", "런타임 애니메이션 로그", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_showBoneMappingLog") || EditorDrawUtility.GetBool(serializedObject, "_showRuntimeAnimationLog"))
            {
                EditorGUILayout.HelpBox("로그가 많아질 수 있으므로 캡처/녹화 QA가 끝나면 끄는 편이 좋습니다.", MessageType.Info);
            }

            EndFoldout(true);
        }

        private bool DrawFoldout(string key, string title)
        {
            EditorGUILayout.Space(4f);

            string editorPrefsKey = $"{EditorPrefsPrefix}.{key}";
            bool expanded = EditorPrefs.GetBool(editorPrefsKey, true);
            bool nextExpanded = EditorGUILayout.BeginFoldoutHeaderGroup(expanded, title);
            if (nextExpanded != expanded)
            {
                EditorPrefs.SetBool(editorPrefsKey, nextExpanded);
            }

            if (nextExpanded)
            {
                EditorGUI.indentLevel++;
            }

            return nextExpanded;
        }

        private static void EndFoldout(bool expanded)
        {
            if (expanded)
            {
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawFolderProperty(string propertyName, string label, string browseTitle)
        {
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            if (property == null)
            {
                EditorGUILayout.HelpBox($"Inspector 필드를 찾을 수 없습니다: {propertyName}", MessageType.Warning);
                return;
            }

            if (property.propertyType != SerializedPropertyType.String)
            {
                EditorGUILayout.PropertyField(property, new GUIContent(label, property.tooltip));
                return;
            }

            EditorGUILayout.BeginHorizontal();
            property.stringValue = EditorGUILayout.TextField(new GUIContent(label, property.tooltip), property.stringValue);
            if (GUILayout.Button("Browse", GUILayout.Width(70)))
            {
                string directory = "";
                try
                {
                    if (!string.IsNullOrEmpty(property.stringValue))
                    {
                        directory = Directory.Exists(property.stringValue)
                            ? property.stringValue
                            : Path.GetDirectoryName(property.stringValue) ?? "";
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[FBXMotionPipelineEditor] 디렉터리 확인 실패: {ex.Message}");
                    directory = "";
                }

                string next = EditorUtility.OpenFolderPanel(browseTitle, directory, "");
                if (!string.IsNullOrEmpty(next))
                {
                    property.stringValue = next;
                }
            }
            EditorGUILayout.EndHorizontal();
        }
    }
}
