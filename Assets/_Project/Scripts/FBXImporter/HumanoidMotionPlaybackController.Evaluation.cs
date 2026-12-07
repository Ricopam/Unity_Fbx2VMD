using System;
using Fbx2Vmd.Profiling;
using UnityEngine;


namespace Fbx2Vmd.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        // 직전 프레임 보정이 남긴 골반·발·소매 날개를 되돌림.
        // 날개는 재생이 쓰지 않는 본이라 보정이 중간에 실패한 프레임에서도 직전 회전이 남지 않게 먼저 되돌림.
        private void RestoreCorrectedBones()
        {
            RestorePelvisCorrectionPoses();
            _footGrounding?.RestoreAppliedPose();
            RestoreFootRotationBindings();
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
            return _footContactStabilizer.TryCaptureBendNormals(
                out leftBendNormal,
                out rightBendNormal);
        }

        private bool TryApplyFootContactStabilization(
            Vector3 leftBendNormal,
            Vector3 rightBendNormal)
        {
            bool isApplied = TryApplyFootContactStabilizationCore(
                leftBendNormal, rightBendNormal);
            // 발 계층 최종 출력의 단발 순간이동을 확산 — 기존 접지 경로의 모든 반환부를 감쌈(발 계획 경로에서는 쓰지 않음).
            if (_useFootStepDiffusion && !UseClipFootPlan)
                using (PerfScope.Measure("PlaybackController.FootStabilization.StepDiffusion"))
                    _footStepDiffuser.TryApply(CurrentTimeSeconds, ClipFrameRate,
                        _isGroundResponseEnabled ? _groundResponse : null, _footGrounding);
            using (PerfScope.Measure("PlaybackController.FootStabilization.PelvisShift"))
            {
                if (isApplied && CanUseSupportCurves)
                    ApplyPreparedSupportCurve(CurrentTimeSeconds * ClipFrameRate);
                if (isApplied)
                    ApplyPelvisLoweringEnvelope(CurrentTimeSeconds * ClipFrameRate);
            }
            // 골반까지 정해진 최종 자세 위에서 손 관통만 마지막으로 뺌. 발 결과와 무관하게 적용해 실패 프레임에서 손이 되돌아가 튀지 않게 함.
            ApplyHandContactPushout(CurrentTimeSeconds * ClipFrameRate);
            // 손 밀기로 정해진 팔 위에서 소매 날개만 몸 밖으로 돌림.
            ApplySleeveFlapPushout(CurrentTimeSeconds * ClipFrameRate);
            return isApplied;
        }

        private bool TryApplyFootContactStabilizationCore(
            Vector3 leftBendNormal,
            Vector3 rightBendNormal)
        {
            ResetGroundingGateStatus();
            // 클립 전체 발 계획이 준비됐으면 프레임 단위 접지 보정(게이트·고정·목표 구동) 대신 계획만 적용함.
            if (IsClipFootPlanActive)
            {
                ApplyClipFootPlan(leftBendNormal, rightBendNormal);
                return true;
            }
            // 발 계획을 쓰기로 했는데 적용할 수 없으면(하체 보정 끔·준비 실패·준비 전) 다리를 고치지 않고 원본 자세 그대로 둠.
            // 실패가 아니라 보정 없는 정상 평가이므로 true를 돌려 손·소매 보정과 재생이 이어지게 함.
            if (UseClipFootPlan)
            {
                LastGroundingGate.evaluation_stage = "uncorrected";
                if (_isGroundResponseEnabled && _isClipFootPlanGroundMissing)
                    LastGroundingStatus = HumanoidFootGroundingStatus.NoGround;
                return true;
            }
            bool goalDriverActive = IsIkGoalFootDriveActive;
            if (goalDriverActive) _footGoalDriver.CaptureValidatedSupport(false, false);
            // 주장 여부는 weight 갱신 전 상태로 판정해 gate가 stabilizer 이전 자세를
            // 보는 alpha=0 순서를 유지함.
            bool driverClaims = goalDriverActive &&
                _footGoalDriver.WouldClaim(CurrentTimeSeconds);
            if (goalDriverActive)
                LastGroundingGate.evaluation_stage = driverClaims
                    ? "ik_goal_drive" : "ik_goal_abstain";
            // gate는 준비된 매 프레임에서 실행 — weight 감쇠·기권 프레임의 접지 보정
            // 공백을 막고, 주장 프레임에는 드라이버가 gate 결과 위에 오버레이함.
            bool gateApplied = ApplyGroundingGate(
                goalDriverActive, driverClaims, leftBendNormal, rightBendNormal,
                out bool earlyResolved);
            if (earlyResolved) return true;
            // gate 적용 프레임은 alpha=0과 같이 stabilizer를 건너뜀.
            bool isApplied = !gateApplied && _footContactStabilizer.TryApply(
                CurrentTimeSeconds,
                leftBendNormal,
                rightBendNormal);
            ApplyGoalDriverOverlay(
                goalDriverActive, driverClaims, gateApplied, isApplied,
                leftBendNormal, rightBendNormal);
            return isApplied || gateApplied;
        }




        private void ResetGroundingGateStatus()
        {
            LastGroundingStatus = _isGroundResponseEnabled
                ? HumanoidFootGroundingStatus.Unavailable : HumanoidFootGroundingStatus.Disabled;
            LastGroundingGate.measured = false;
            LastGroundingGate.evaluation_stage = "unavailable";
            LastGroundingGate.raw_pass = LastGroundingGate.held_pass = false;
            LastGroundingGate.used_physical_reach = false;
            LastGroundingGate.pelvis_offset_m = 0f;
            LastGroundingGate.pelvis_maximum_offset_m = 0f;
            LastGroundingGate.left = LastGroundingGate.right = null;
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

        private void InitializeEditorReferenceCorrections(
            Animator targetAnimator,
            AnimationClip clip,
            GameObject sourceModelAsset)
        {
            _poseReferencePlayer.InitializeFromSourceModel(sourceModelAsset, clip, _sourceClipCleanup.AssetOf(clip));
            _sourceToTargetRotation *= Quaternion.Inverse(_poseReferencePlayer.InitialRootRotation);
            _footContactStabilizer.Initialize(
                targetAnimator,
                clip,
                _player.EvaluateAt,
                _poseReferencePlayer,
                sourceModelAsset?.name);
            // 초기화는 항상 수행해 세터 시점과 무관하게 둠 — 적용만 플래그로 게이트함.
            _footGoalDriver.TryInitialize(
                targetAnimator, _footContactStabilizer, clip.frameRate);
            if (_footGrounding != null)
            {
                PrepareFootGrounding(clip);
            }
        }

        // 착지 후보 평가가 Goal에 복제한 기존 밑창 기준을 바꾸지 않도록 뒤에서 준비함.
        private void PrepareFootGrounding(AnimationClip clip)
        {
            bool groundingPrepared = _footGrounding.TryPrepare(_footContactStabilizer.SourceSamples,
                _footContactStabilizer.SourceHumanScale, clip, EvaluateEditorContactReference,
                _footContactStabilizer.IntentEstimate);
            if (groundingPrepared)
                _footGrounding.PrepareReleaseReferences(clip, EvaluateEditorContactReference, _groundResponse);
            // goal 드라이버에 밑창 정점을 공유 — 발끝 본 스냅만으로는 회전된 발의
            // 밑창 정점이 지면 아래로 파고드는 침투를 막지 못함. 프로브가 없으면
            // 기존 발끝 스냅 폴백이 그대로 적용됨.
            if (_footGoalDriver.IsInitialized)
            {
                if (_footGrounding.TryGetSoleProbeLocalOffsets(true, out Vector3[] leftSole))
                    _footGoalDriver.SetSoleProbes(true, leftSole);
                if (_footGrounding.TryGetSoleProbeLocalOffsets(false, out Vector3[] rightSole))
                    _footGoalDriver.SetSoleProbes(false, rightSole);
            }
            if (groundingPrepared)
            {
                _footGrounding.PrepareTouchdownReferences(clip, EvaluateEditorContactReference, _groundResponse);
                _footGrounding.PrepareReleaseSmoothing(clip, EvaluateEditorContactReference, _groundResponse);
            }
        }

        private void EvaluateEditorContactReference(float timeSeconds)
        {
            _footGrounding?.RestoreAppliedPose();
            RestoreFootRotationBindings();
            _player.EvaluateAt(timeSeconds);
            if (!_poseReferencePlayer.TryEvaluateArmDirectionsAt(timeSeconds, out var reference) ||
                !_poseFrameEditor.TryApplyArmDirectionReference(reference, out _))
                throw new InvalidOperationException("접지 시작 자세의 상체 기준을 평가하지 못했습니다.");
            ApplyFootRotationReference(timeSeconds);
            _armSupportPoseApplier.Apply();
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
        // 실험 경로 — goal IK 드라이브가 켜져도 gate는 매 프레임 실행되고
        // 드라이버는 주장 프레임에만 gate 결과 위에 오버레이됨.
        private bool _useIkGoalFootDrive;
        private float _footGoalAlpha;
        // 소스 클립의 단발 불연속으로 정지 발이 순간이동할 때 확산 적용 여부.
        private bool _useFootStepDiffusion;
        private HumanoidFootGrounding _footGrounding;
        private HumanoidFootRotationBinding _leftFootRotation;
        private HumanoidFootRotationBinding _rightFootRotation;
        private Quaternion _sourceToTargetRotation = Quaternion.identity;

    }
}
