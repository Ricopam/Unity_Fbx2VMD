using UnityEngine;

namespace FbxMotion.FBXImporter
{
    public partial class HumanoidThumbDeformationGuard
    {
        private int ProjectThumbProximalIntoPalmFrame(Transform proximal, Transform intermediate, bool isRightThumb)
        {
            if (!TryBuildPalmFrame(isRightThumb, out Vector3 sideAxis, out Vector3 palmNormal, out Vector3 forwardAxis))
            {
                return 0;
            }

            if (!TryResolveProjectedDirection(
                    proximal, intermediate, isRightThumb,
                    sideAxis, palmNormal, forwardAxis,
                    out Vector3 direction,
                    out Vector3 targetDirection))
            {
                return 0;
            }

            // 방향 차이만 proximal 월드 회전에 얹고, 본 길이나 위치는 직접 바꾸지 않습니다.
            return ApplyProjectionCorrection(proximal, direction, targetDirection);
        }

        private int ApplyProjectionCorrection(
            Transform proximal, Vector3 direction, Vector3 targetDirection)
        {
            Quaternion correctedWorldRotation = Quaternion.FromToRotation(direction, targetDirection) * proximal.rotation;
            ApplyWorldRotationCorrection(proximal, correctedWorldRotation);
            return 1;
        }

        private bool TryResolveThumbDirections(
            Transform proximal,
            Transform intermediate,
            bool isRightThumb,
            out Vector3 direction,
            out Vector3 indexDirection,
            out bool hasIndexDirection)
        {
            Transform hand = targetAnimator.GetBoneTransform(isRightThumb ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            Transform index = targetAnimator.GetBoneTransform(isRightThumb ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
            direction = intermediate.position - proximal.position;
            if (!TryNormalize(direction, out direction))
            {
                indexDirection = Vector3.zero;
                hasIndexDirection = false;
                return false;
            }

            indexDirection = Vector3.zero;
            hasIndexDirection =
                hand != null &&
                index != null &&
                TryNormalize(index.position - hand.position, out indexDirection);
            return true;
        }

        private struct ThumbProjectionLimits
        {
            internal float MinNormal;
            internal float MaxNormal;
            internal float MaxSpreadAngle;
            internal float IndexSpreadGuardWeight;
            internal float ProjectionGuardWeight;
        }

        private ThumbProjectionLimits ResolveProjectionLimits()
        {
            var limits = new ThumbProjectionLimits
            {
                MinNormal = Mathf.Clamp01(thumbProjectionMinPalmNormal),
                IndexSpreadGuardWeight = thumbIndexSpreadGuardWeight,
                ProjectionGuardWeight = thumbProjectionGuardWeight
            };
            limits.MaxNormal = Mathf.Clamp(Mathf.Max(thumbProjectionMaxPalmNormal, limits.MinNormal), 0f, 1f);
            limits.MaxSpreadAngle = Mathf.Clamp(thumbIndexMaxSpreadAngle, 0f, 90f);
            return limits; }

        private bool TryResolveProjectedDirection(
            Transform proximal, Transform intermediate, bool isRightThumb,
            Vector3 sideAxis, Vector3 palmNormal, Vector3 forwardAxis,
            out Vector3 direction,
            out Vector3 targetDirection)
        {
            ThumbProjectionLimits limits = ResolveProjectionLimits();
            targetDirection = Vector3.zero;
            if (!TryResolveThumbDirections(
                    proximal, intermediate, isRightThumb,
                    out direction, out Vector3 indexDirection, out bool hasIndexDirection))
            {
                return false;
            }
            return ThumbPoseDirectionCalculator.TryCalculateCorrectedDirection(
                direction,
                indexDirection,
                hasIndexDirection,
                sideAxis,
                palmNormal,
                forwardAxis,
                limits.MinNormal,
                limits.MaxNormal,
                limits.MaxSpreadAngle,
                limits.IndexSpreadGuardWeight,
                limits.ProjectionGuardWeight,
                out targetDirection); }

        private int StraightenThumbSegmentBend(Transform proximal, Transform intermediate, Transform distal)
        {
            if (!TryResolveStraightenedDirection(
                    proximal, intermediate, distal,
                    out Vector3 intermediateDirection,
                    out Vector3 targetDirection))
            {
                return 0;
            }

            Quaternion correctedWorldRotation = Quaternion.FromToRotation(intermediateDirection, targetDirection) * intermediate.rotation;
            ApplyWorldRotationCorrection(intermediate, correctedWorldRotation);
            return 1;
        }

        private bool TryResolveStraightenedDirection(
            Transform proximal, Transform intermediate, Transform distal,
            out Vector3 intermediateDirection,
            out Vector3 targetDirection)
        {
            intermediateDirection = Vector3.zero;
            targetDirection = Vector3.zero;
            if (thumbSegmentStraightenWeight <= 0f || thumbMaxSegmentBendAngle >= 59.999f)
            {
                return false;
            }
            Vector3 proximalDirection = intermediate.position - proximal.position;
            intermediateDirection = distal.position - intermediate.position;
            if (!TryNormalize(proximalDirection, out proximalDirection) ||
                !TryNormalize(intermediateDirection, out intermediateDirection))
            {
                return false;
            }
            return ThumbPoseDirectionCalculator.TryCalculateStraightenedDirection(
                proximalDirection,
                intermediateDirection,
                thumbMaxSegmentBendAngle,
                thumbSegmentStraightenWeight,
                out targetDirection);
        }

        private bool TryCalculateThumbAndIndexDirections(
            bool isRightThumb,
            out Vector3 thumbDirection,
            out Vector3 indexDirection)
        {
            thumbDirection = Vector3.zero;
            indexDirection = Vector3.zero;
            ResolveHandChainBones( isRightThumb, out Transform hand, out Transform thumbProximal, out Transform thumbIntermediate, out Transform indexProximal, out Transform indexIntermediate);

            if (thumbProximal != null && thumbIntermediate != null)
            {
                thumbDirection = thumbIntermediate.position - thumbProximal.position;
            }
            else if (hand != null && thumbProximal != null)
            {
                thumbDirection = thumbProximal.position - hand.position;
            }

            if (hand != null && indexProximal != null)
            {
                indexDirection = indexProximal.position - hand.position;
            }
            else if (indexProximal != null && indexIntermediate != null)
            {
                indexDirection = indexIntermediate.position - indexProximal.position;
            }
            return TryNormalize(thumbDirection, out thumbDirection) && TryNormalize(indexDirection, out indexDirection);
        }

        private void ResolveHandChainBones(
            bool isRightThumb,
            out Transform hand,
            out Transform thumbProximal,
            out Transform thumbIntermediate,
            out Transform indexProximal,
            out Transform indexIntermediate)
        {
            hand = targetAnimator.GetBoneTransform(isRightThumb ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            thumbProximal = targetAnimator.GetBoneTransform(
                isRightThumb ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal);
            thumbIntermediate = targetAnimator.GetBoneTransform(
                isRightThumb ? HumanBodyBones.RightThumbIntermediate : HumanBodyBones.LeftThumbIntermediate);
            indexProximal = targetAnimator.GetBoneTransform(
                isRightThumb ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
            indexIntermediate = targetAnimator.GetBoneTransform(
                isRightThumb ? HumanBodyBones.RightIndexIntermediate : HumanBodyBones.LeftIndexIntermediate);
        }

        private bool TryBuildPalmFrame(bool isRightThumb, out Vector3 sideAxis, out Vector3 palmNormal, out Vector3 forwardAxis)
        {
            sideAxis = Vector3.zero;
            palmNormal = Vector3.zero;
            forwardAxis = Vector3.zero;
            Transform hand = targetAnimator.GetBoneTransform(isRightThumb ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            Transform index = targetAnimator.GetBoneTransform(isRightThumb ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
            Transform middle = targetAnimator.GetBoneTransform(isRightThumb ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
            Transform little = targetAnimator.GetBoneTransform(isRightThumb ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
            if (hand == null || index == null || middle == null || little == null)
            {
                return false;
            }
            Vector3 rawSide = index.position - little.position;
            if (isRightThumb)
            {
                rawSide = -rawSide;
            }
            Vector3 rawForward = ((index.position + middle.position + little.position) / 3f) - hand.position;
            if (!TryNormalize(rawSide, out sideAxis) ||
                !TryNormalize(rawForward, out forwardAxis) ||
                !TryNormalize(Vector3.Cross(sideAxis, forwardAxis), out palmNormal) ||
                !TryNormalize(Vector3.Cross(palmNormal, sideAxis), out forwardAxis))
            {
                return false;
            }
            return true;
        }

        private void ApplyWorldRotationCorrection(Transform targetTransform, Quaternion correctedWorldRotation)
        {
            Quaternion rawLocalRotation = _lastRawLocalRotations.TryGetValue(targetTransform, out Quaternion lastRawRotation)
                ? lastRawRotation
                : targetTransform.localRotation;

            targetTransform.rotation = correctedWorldRotation;
            _lastRawLocalRotations[targetTransform] = rawLocalRotation;
            _lastCorrectedLocalRotations[targetTransform] = targetTransform.localRotation;
        }
    }
}
