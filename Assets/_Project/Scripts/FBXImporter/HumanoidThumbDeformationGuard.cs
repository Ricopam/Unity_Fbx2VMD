using UnityEngine;

namespace FbxMotion.FBXImporter
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(CorrectionPassOrder.ThumbDeformation)]
    public partial class HumanoidThumbDeformationGuard : MonoBehaviour
    {


        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnEnable()
        {
            InitializeIfNeeded();
        }

        private void LateUpdate()
        {
            if (!InitializeIfNeeded())
            {
                return;
            }
            int changed = 0;
            if (clampHumanoidThumbRotations)
            {
                changed += ClampThumbBoneRotations();
            }
            if (enableThumbVisualLengthGuard)
            {
                changed += PreserveThumbVisualLength();
            }
            changed += SyncDetachedThumbBaseHelperTransforms();
            _lastFrameCorrectionCount = changed;
            _correctionsAppliedTotal += changed;
            if (changed > 0)
            {
                _framesWithCorrections++;
            }
            if (changed > 0 && logCorrections && !_warningLogged)
            {
                Debug.LogWarning($"[HumanoidThumbDeformationGuard] 엄지 본 localRotation {changed}개를 최종 렌더 포즈에서 제한했습니다.");
                _warningLogged = true;
            }
        }

        private int ClampThumbBoneRotations()
        {
            int changed = 0;
            foreach (HumanBodyBones thumbBone in ThumbBones)
            {
                Transform thumbTransform = targetAnimator.GetBoneTransform(thumbBone);
                if (thumbTransform == null)
                {
                    continue;
                }
                if (TryClampTransformRotation(
                        thumbTransform,
                        GetThumbRotationOffset(thumbBone),
                        GetLimit(thumbBone)))
                {
                    changed++;
                }
            }
            changed += ClampThumbBaseHelperTransforms();
            return changed;
        }

        // 베이스라인 회전이 잡힌 한 개의 대상에 오프셋 적용 회전을 클램프한다.
        private bool TryClampTransformRotation(
            Transform thumbTransform, Quaternion offsetRotation, float limit)
        {
            if (thumbTransform == null ||
                !_initialLocalRotations.TryGetValue(thumbTransform, out Quaternion initialRotation))
            {
                return false;
            }
            Quaternion rawRotation = GetCurrentRawLocalRotation(thumbTransform);
            if (!IsFinite(rawRotation))
            {
                SetCorrectedLocalRotation(thumbTransform, initialRotation, initialRotation);
                return true;
            }
            if (!ThumbLocalRotationCalculator.TryCalculateCorrection(
                    initialRotation,
                    rawRotation,
                    thumbTransform.localRotation,
                    offsetRotation,
                    limit,
                    out Quaternion correctedRotation))
            {
                return false;
            }
            SetCorrectedLocalRotation(thumbTransform, rawRotation, correctedRotation);
            return true;
        }

        public void RecaptureBaseline()
        {
            ClearCapturedState();
            if (!InitializeIfNeeded())
            {
                return;
            }
            CaptureInitialThumbPoses();
            CaptureThumbBaseHelperRotations();
            CaptureDetachedThumbBaseHelperSources();
        }

        private void ClearCapturedState()
        {
            _initialLocalRotations.Clear();
            _initialLocalPositions.Clear();
            _thumbBaseHelperTransforms.Clear();
            _detachedThumbBaseHelperSources.Clear();
            _detachedThumbBaseSourceInitialLocalRotations.Clear();
            _detachedThumbBaseInitialRelativeRotations.Clear();
            _detachedThumbBaseInitialDistances.Clear();
            _lastRawLocalRotations.Clear();
            _lastCorrectedLocalRotations.Clear();
            _cachedThumbSides.Clear();
            _warningLogged = false;
            _lastFrameCorrectionCount = 0;
            _correctionsAppliedTotal = 0;
            _framesWithCorrections = 0;
        }

        private void CaptureInitialThumbPoses()
        {
            foreach (HumanBodyBones thumbBone in ThumbBones)
            {
                Transform thumbTransform = targetAnimator.GetBoneTransform(thumbBone);
                if (thumbTransform == null || _initialLocalRotations.ContainsKey(thumbTransform))
                {
                    continue;
                }
                _initialLocalRotations[thumbTransform] = thumbTransform.localRotation;
                _initialLocalPositions[thumbTransform] = thumbTransform.localPosition;
                CacheThumbSide(thumbTransform, IsRightHumanThumbBone(thumbBone));
            }
        }

        private bool InitializeIfNeeded()
        {
            if (targetAnimator == null)
            {
                targetAnimator = GetComponent<Animator>();
            }

            return targetAnimator != null &&
                targetAnimator.avatar != null &&
                targetAnimator.avatar.isValid &&
                targetAnimator.avatar.isHuman;
        }

        private float GetLimit(HumanBodyBones thumbBone)
        {
            switch (thumbBone)
            {
                case HumanBodyBones.LeftThumbProximal:
                case HumanBodyBones.RightThumbProximal:
                    return proximalMaxLocalAngle;
                case HumanBodyBones.LeftThumbIntermediate:
                case HumanBodyBones.RightThumbIntermediate:
                    return intermediateMaxLocalAngle;
                case HumanBodyBones.LeftThumbDistal:
                case HumanBodyBones.RightThumbDistal:
                    return distalMaxLocalAngle;
                default:
                    return 0f;
            }
        }

        private int ClampThumbBaseHelperTransforms()
        {
            int changed = 0;
            foreach (Transform thumbTransform in _thumbBaseHelperTransforms)
            {
                if (thumbTransform == null)
                {
                    continue;
                }
                if (TryClampTransformRotation(
                        thumbTransform,
                        GetProximalRotationOffsetRotation(thumbTransform),
                        proximalMaxLocalAngle))
                {
                    changed++;
                }
            }
            return changed;
        }

        private int PreserveThumbVisualLength()
        {
            bool isProjectionInactive = thumbProjectionGuardWeight <= 0f ||
                (thumbProjectionMinPalmNormal <= 0.001f && thumbProjectionMaxPalmNormal >= 0.999f);
            bool isSpreadInactive = thumbIndexSpreadGuardWeight <= 0f || thumbIndexMaxSpreadAngle >= 89.999f;
            bool isBendInactive = thumbSegmentStraightenWeight <= 0f || thumbMaxSegmentBendAngle >= 59.999f;
            if (isProjectionInactive && isSpreadInactive && isBendInactive)
            {
                return 0;
            }

            return PreserveThumbVisualLength(false) + PreserveThumbVisualLength(true);
        }

        private int PreserveThumbVisualLength(bool isRightThumb)
        {
            Transform proximal = targetAnimator.GetBoneTransform(
                isRightThumb ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal);
            Transform intermediate = targetAnimator.GetBoneTransform(
                isRightThumb ? HumanBodyBones.RightThumbIntermediate : HumanBodyBones.LeftThumbIntermediate);
            Transform distal = targetAnimator.GetBoneTransform(
                isRightThumb ? HumanBodyBones.RightThumbDistal : HumanBodyBones.LeftThumbDistal);

            if (proximal == null || intermediate == null)
            {
                return 0;
            }

            int changed = ProjectThumbProximalIntoPalmFrame(proximal, intermediate, isRightThumb);
            if (distal != null)
            {
                changed += StraightenThumbSegmentBend(proximal, intermediate, distal);
            }

            return changed;
        }


    }
}