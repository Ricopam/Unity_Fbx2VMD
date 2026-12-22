using UnityEngine;

namespace FbxMotion.FBXImporter
{
    // 루트 델타·스케일 레퍼런스 계산을 담당하는 partial 분할.
    public partial class PoseSpaceRetargeter
    {
        private float CalculateSafeScaleRatio(Transform ghostHip, Transform targetHip)
        {
            bool hasAnimatorScale = ghostAnimator != null && targetAnimator != null;
            float ghostHumanScale = hasAnimatorScale ? ghostAnimator.humanScale : 0f;
            float targetHumanScale = hasAnimatorScale ? targetAnimator.humanScale : 0f;
            bool hasHipPositions = ghostHip != null && targetHip != null;
            float ghostHipY = hasHipPositions ? ghostHip.position.y : 0f;
            float targetHipY = hasHipPositions ? targetHip.position.y : 0f;

            float ratio = RetargetingScaleRatioCalculator.CalculateSafeScaleRatio(
                _scaleRatio,
                hasAnimatorScale,
                ghostHumanScale,
                targetHumanScale,
                _initialGhostHipHeight,
                _initialTargetHipHeight,
                hasHipPositions,
                ghostHipY,
                targetHipY,
                out bool usedInvalidFallback);
            if (usedInvalidFallback)
            {
                LogPoseWarning("Invalid retarget scale ratio. Falling back to 1.0.");
            }

            return ratio;
        }

        private void CacheInitialHipHeights()
        {
            Transform ghostHip = ghostAnimator != null ? ghostAnimator.GetBoneTransform(HumanBodyBones.Hips) : null;
            Transform targetHip = targetAnimator != null ? targetAnimator.GetBoneTransform(HumanBodyBones.Hips) : null;

            if (ghostHip != null && IsFinite(ghostHip.position.y) && Mathf.Abs(ghostHip.position.y) > 0.01f)
            {
                _initialGhostHipHeight = Mathf.Abs(ghostHip.position.y);
            }

            if (targetHip != null && IsFinite(targetHip.position.y) && Mathf.Abs(targetHip.position.y) > 0.01f)
            {
                _initialTargetHipHeight = Mathf.Abs(targetHip.position.y);
            }
        }

        private void CacheTargetReferenceBodyPosition()
        {
            _hasTargetReferenceBodyPosition = false;
            _hasPreviousBodyRootMotionPosition = false;

            if (_targetHandler == null)
            {
                return;
            }

            var targetPose = new HumanPose();
            _targetHandler.GetHumanPose(ref targetPose);
            if (!IsFinite(targetPose.bodyPosition))
            {
                return;
            }

            _targetReferenceBodyPosition = targetPose.bodyPosition;
            _hasTargetReferenceBodyPosition = true;
        }

        private Vector3 ExtractBodyPositionXZRootDelta(Vector3 bodyPosition)
        {
            if (!useBodyPositionXZRootMotion || !_hasTargetReferenceBodyPosition)
            {
                _hasPreviousBodyRootMotionPosition = false;
                return Vector3.zero;
            }

            Vector3 current = new Vector3(bodyPosition.x, 0f, bodyPosition.z);
            if (!IsFinite(current))
            {
                _hasPreviousBodyRootMotionPosition = false;
                return Vector3.zero;
            }

            return AdvanceBodyRootMotionPosition(current);
        }

        private Vector3 AdvanceBodyRootMotionPosition(Vector3 current)
        {
            if (!_hasPreviousBodyRootMotionPosition)
            {
                _previousBodyRootMotionPosition = current;
                _hasPreviousBodyRootMotionPosition = true;
                return Vector3.zero;
            }

            Vector3 delta = current - _previousBodyRootMotionPosition;
            _previousBodyRootMotionPosition = current;
            if (!IsFinite(delta))
            {
                return Vector3.zero;
            }

            delta.y = 0f;
            return delta;
        }

        private Vector3 ExtractEditorRootTranslationDelta(Vector3 ghostDelta)
        {
#if UNITY_EDITOR
            return RetargetingEditorReferenceHooks.PoseReference?.ExtractRootTranslationDelta(this, ghostDelta) ?? Vector3.zero;
#else
            return Vector3.zero;
#endif
        }

        private void ResetEditorHumanoidRootTranslationReferenceState()
        {
#if UNITY_EDITOR
            RetargetingEditorReferenceHooks.PoseReference?.ResetRootTranslationState(this);
#endif
        }

#if UNITY_EDITOR
#endif
    }
}
