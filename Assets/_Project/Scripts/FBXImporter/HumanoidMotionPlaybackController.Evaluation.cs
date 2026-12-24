using System;
using FbxMotion.Profiling;
using UnityEngine;


namespace FbxMotion.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        // 직전 프레임 보정이 남긴 골반·발·손가락·소매 날개를 되돌림.
        // 날개는 재생이 쓰지 않는 본이라 보정이 중간에 실패한 프레임에서도 직전 회전이 남지 않게 먼저 되돌림.
        private void RestoreCorrectedBones()
        {
            RestoreClipFootPlanPose();
            RestoreFootRotationBindings();
            _leftFingerConform?.RestoreApplied();
            _rightFingerConform?.RestoreApplied();
            _sleeveFlapField?.ResetToRest();
        }

        private bool EvaluateCurrentPoseWithCorrection(bool applyFootStabilization = true)
        {
            // 원본 자세와 상체 보정 뒤에 발 접촉을 마지막으로 고정함.
            RestoreCorrectedBones();
            if (!TrySamplePoseAndBendNormals( out Vector3 leftBendNormal, out Vector3 rightBendNormal))
            {
                return false;
            }

            if (!TryApplyArmDirectionCorrection())
            {
                return false;
            }

            int frameIndex = CurrentFrameIndex;
            ApplyFootRotationReference(CurrentTimeSeconds);
            bool isApplied = ApplyPoseFrameEdit(frameIndex);

            if (!isApplied || !applyFootStabilization)
            {
                return isApplied;
            }

            using (PerfScope.Measure("PlaybackController.FootStabilization"))
            {
                return TryApplyFootContactStabilization( leftBendNormal, rightBendNormal);
            }
        }

        private bool TrySamplePoseAndBendNormals(
            out Vector3 leftBendNormal, out Vector3 rightBendNormal)
        {
            using (PerfScope.Measure("PlaybackController.PoseSample"))
            {
                _player.EvaluateAt(CurrentTimeSeconds);
                return TryCaptureFootBendNormals(
                    out leftBendNormal, out rightBendNormal);
            }
        }

        private bool ApplyPoseFrameEdit(int frameIndex)
        {
            bool isApplied;
            using (PerfScope.Measure("PlaybackController.PoseFrameEdit"))
            {
                isApplied = _poseCorrectionDocument == null ||
                    !_poseCorrectionDocument.HasFrameCorrection(frameIndex) ||
                    _poseFrameEditor.TryApply(
                        _poseCorrectionDocument,
                        frameIndex);
                _armSupportPoseApplier.Apply();
            }
            return isApplied;
        }

        private bool TryApplyArmDirectionCorrection()
        {
            if (!_poseReferencePlayer.IsInitialized)
            {
                return true;
            }

            if (!_poseReferencePlayer.TryEvaluateArmDirectionsAt(
                    CurrentTimeSeconds,
                    out HumanoidArmDirectionReference reference))
            {
                return false;
            }

            return _poseFrameEditor.TryApplyArmDirectionReference(
                reference,
                out _);
        }

        private bool TryCaptureFootBendNormals(
            out Vector3 leftBendNormal,
            out Vector3 rightBendNormal)
        {
            leftBendNormal = rightBendNormal = Vector3.zero;
            // 계획용 다리 본을 찾기 전에는 굽힘 방향을 쓸 곳이 없으므로 재지 않음.
            if (_planLegs == null)
                return true;
            leftBendNormal = CapturePlanBendNormal(_planLegs[0]);
            rightBendNormal = CapturePlanBendNormal(_planLegs[1]);
            return IsFinite(leftBendNormal) && IsFinite(rightBendNormal);
        }

        private bool TryApplyFootContactStabilization(
            Vector3 leftBendNormal,
            Vector3 rightBendNormal)
        {
            bool isApplied = TryApplyFootContactStabilizationCore(
                leftBendNormal, rightBendNormal);
            // 골반·다리까지 정해진 최종 자세 위에서 손 관통만 마지막으로 뺌.
            ApplyHandContactPushout(CurrentTimeSeconds * ClipFrameRate);
            ApplyFingerContactConform(CurrentTimeSeconds * ClipFrameRate);
            // 손 밀기로 정해진 팔 위에서 소매 날개만 몸 밖으로 돌림.
            ApplySleeveFlapPushout(CurrentTimeSeconds * ClipFrameRate);
            return isApplied;
        }

        private bool TryApplyFootContactStabilizationCore(
            Vector3 leftBendNormal,
            Vector3 rightBendNormal)
        {
            ResetGroundingStatus();
            if (IsClipFootPlanActive)
            {
                ApplyClipFootPlan(leftBendNormal, rightBendNormal);
                return true;
            }
            // 계획을 적용할 수 없으면(하체 보정 끔·준비 실패·준비 전) 다리를 고치지 않고 보정 전 자세(발 IK 포함) 그대로 둠.
            // 실패가 아니라 보정 없는 정상 평가이므로 true를 돌려 손·소매 보정과 재생이 이어지게 함.
            if (_isGroundResponseEnabled && _isClipFootPlanGroundMissing)
                LastGroundingStatus = HumanoidFootGroundingStatus.NoGround;
            else if (_isGroundResponseEnabled && _isClipFootPlanPreparationFailed)
                LastGroundingStatus = HumanoidFootGroundingStatus.PreparationFailed;
            return true;
        }

        private void ResetGroundingStatus()
        {
            LastGroundingStatus = _isGroundResponseEnabled
                ? HumanoidFootGroundingStatus.Unavailable : HumanoidFootGroundingStatus.Disabled;
        }

        private void InitializeFootRotationBindings(Animator animator)
        {
            if (animator == null || !animator.isHuman)
                return;
            _sourceToTargetRotation = animator.transform.rotation;
            HumanoidFootRotationBinding.TryCreate(animator.GetBoneTransform(HumanBodyBones.LeftFoot),
                animator.GetBoneTransform(HumanBodyBones.LeftToes), animator.transform.up, out _leftFootRotation);
            HumanoidFootRotationBinding.TryCreate(animator.GetBoneTransform(HumanBodyBones.RightFoot),
                animator.GetBoneTransform(HumanBodyBones.RightToes), animator.transform.up, out _rightFootRotation);
        }

        private void RestoreFootRotationBindings()
        {
            _leftFootRotation?.RestoreAppliedRotation();
            _rightFootRotation?.RestoreAppliedRotation();
        }

        private void ApplyFootRotationReference(float timeSeconds)
        {
            if (!HasFootRotationReference)
                return;
            if (_poseReferencePlayer.TryEvaluateFootFramesAt(timeSeconds, out var left, out var right) &&
                _leftFootRotation.TryApplyWorldFrame(_sourceToTargetRotation * left) &&
                _rightFootRotation.TryApplyWorldFrame(_sourceToTargetRotation * right))
                return;
            RestoreFootRotationBindings();
            throw new InvalidOperationException("준비된 발 회전 기준을 적용하지 못했습니다.");
        }

        private void InitializeEditorReferenceCorrections(AnimationClip clip, GameObject sourceModelAsset)
        {
            _poseReferencePlayer.InitializeFromSourceModel(sourceModelAsset, clip, _sourceClipCleanup.AssetOf(clip));
            _sourceToTargetRotation *= Quaternion.Inverse(_poseReferencePlayer.InitialRootRotation);
        }

        private static void ValidateTime(float timeSeconds, string parameterName)
        {
            if (float.IsNaN(timeSeconds) ||
                float.IsInfinity(timeSeconds) ||
                timeSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }
        }

        private bool _isGroundResponseEnabled;
        private HumanoidFootRotationBinding _leftFootRotation;
        private HumanoidFootRotationBinding _rightFootRotation;
        private Quaternion _sourceToTargetRotation = Quaternion.identity;
    }
}
